namespace Bg3Editor.Core;

/// <summary>
/// Removes every item a character is carrying or wearing, including the contents
/// of bags, and drops every inventory, owner, and factory reference to those items.
/// </summary>
public static class ItemRemover
{
    private const ulong None = ulong.MaxValue;

    public static HashSet<string> RemoveStartingItems(LsfDocument globals, NewAgeBlob blob, string characterId)
    {
        if (!blob.EntityIndex.TryGetValue(characterId, out int character))
            throw new SaveFormatException("That character is no longer in this save.");

        var inventories = InventoriesOwnedBy(blob, characterId);
        if (inventories.Count == 0)
            throw new SaveFormatException("That character has no pack to clear.");

        var items = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nestedInventories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var droppedRecords = new Dictionary<string, HashSet<ulong>>(StringComparer.Ordinal);
        foreach (var inventory in inventories)
            Collect(blob, inventory, items, nestedInventories, droppedRecords);

        AddStackMembers(blob, items);

        var removed = new HashSet<string>(items, StringComparer.OrdinalIgnoreCase);
        foreach (var inventory in nestedInventories)
            removed.Add(inventory);

        foreach (var item in items)
            UnlinkItem(blob, item, droppedRecords);

        foreach (var inventory in inventories.Concat(nestedInventories))
            ClearContainer(blob, inventory);

        RemoveOwnerListEntries(blob, items);

        foreach (var item in items)
            globals.RemoveFactoryItem(item);
        globals.FinishFactoryRemoval();

        var removedIndexes = removed
            .Where(id => blob.EntityIndex.ContainsKey(id))
            .Select(id => blob.EntityIndex[id])
            .ToHashSet();

        // Inventory type rows have no owner map. They stay in the same order as
        // the inventory owner rows, so a removed bag inventory has to drop the
        // matching type row as well.
        bool[]? keepInventory = null;
        if (blob.ByName.TryGetValue("game.inventory.v1.IsOwnedComponent", out var ownedInventories) && ownedInventories.Owners != null)
        {
            keepInventory = new bool[ownedInventories.RowCount];
            for (int row = 0; row < ownedInventories.RowCount; row++)
                keepInventory[row] = !removedIndexes.Contains(ownedInventories.Owners[row]);
        }

        foreach (var table in blob.Tables.ToList())
        {
            if (table.Owners == null) continue;
            blob.CompactTable(table.Name, row => !removedIndexes.Contains(table.Owners![row]));
        }

        if (keepInventory != null
            && blob.ByName.TryGetValue("game.inventory.v3.Type", out var types)
            && types.Owners == null
            && types.RowCount == keepInventory.Length)
        {
            blob.CompactTable(types.Name, row => keepInventory[row]);
        }

        // Side records stay in place. Stack and slot lists use end offsets that
        // sit on the next record, so deleting those records would break the
        // neighbouring list. Unreferenced item identifiers are cleared below.
        _ = droppedRecords;

        blob.RemoveEntities(removedIndexes);
        ClearSlotReferences(blob, removed);
        ClearMemberInventoryReferences(blob, removed);
        ClearStackReferences(blob, removed);
        ClearHotbarReferences(blob, removed);
        ForgetUnreferencedGuids(blob, removed);
        RefuseLeftoverReferences(globals, blob, removed);
        InventoryGuard.Validate(blob);
        return removed;
    }

    public static List<string> StartingItemNames(LsfDocument globals, NewAgeBlob blob, string characterId)
    {
        if (!blob.EntityIndex.TryGetValue(characterId, out int character))
            return new List<string>();
        var inventories = InventoriesOwnedBy(blob, characterId);
        var items = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dropped = new Dictionary<string, HashSet<ulong>>(StringComparer.Ordinal);
        foreach (var inventory in inventories)
            Collect(blob, inventory, items, nested, dropped);
        var names = new List<string>();
        foreach (var item in ItemAdder.ReadFactoryItems(globals))
        {
            if (items.Contains(item.EntityId))
                names.Add(item.Stats);
        }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    private static void Collect(NewAgeBlob blob, string inventoryId, HashSet<string> items, HashSet<string> nestedInventories, Dictionary<string, HashSet<ulong>> dropped)
    {
        if (!blob.EntityIndex.TryGetValue(inventoryId, out int inventory)) return;
        if (!blob.TryOwnerRow("game.inventory.v1.ContainerComponent", inventory, out int row)) return;
        foreach (var slotAt in ContainerSlots(blob, row))
            AddDrop(dropped, "game.inventory.v0.ContainerSlotData", slotAt);
        foreach (var item in ContainerItems(blob, row))
        {
            if (!items.Add(item)) continue;
            foreach (var child in InventoriesOwnedBy(blob, item))
            {
                nestedInventories.Add(child);
                Collect(blob, child, items, nestedInventories, dropped);
            }
        }
    }

    private static void AddStackMembers(NewAgeBlob blob, HashSet<string> items)
    {
        if (!blob.ByName.TryGetValue("game.inventory.v0.StackMemberComponent", out var table) || table.Owners == null)
            return;
        bool added;
        do
        {
            added = false;
            for (int row = 0; row < table.RowCount; row++)
            {
                string item = blob.Entities[table.Owners[row]].ToText();
                if (items.Contains(item)) continue;
                string holder = new LarianGuid(blob.ReadData(blob.ReadU64(table.Name, row, 0), 16).ToArray()).ToText();
                if (!items.Contains(holder)) continue;
                items.Add(item);
                added = true;
            }
        }
        while (added);
    }

    private static void UnlinkItem(NewAgeBlob blob, string itemId, Dictionary<string, HashSet<ulong>> dropped)
    {
        if (!blob.EntityIndex.TryGetValue(itemId, out int entity)) return;
        if (blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out int memberRow))
        {
            ulong memberAt = blob.ReadU64("game.inventory.v0.MemberComponent", memberRow, 0);
            AddDrop(dropped, "game.inventory.v0.MemberData", memberAt);
        }
        if (blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out int stackRow))
        {
            ulong stackAt = blob.ReadU64("game.inventory.v0.NewStackComponent", stackRow, 0);
            AddDrop(dropped, "game.inventory.v0.Stack", stackAt);
            var stack = blob.ReadData(stackAt, 32);
            ulong entriesBegin = BinaryUtil.U64(stack, 16);
            ulong entriesEnd = BinaryUtil.U64(stack, 24);
            if (entriesEnd > entriesBegin && (entriesEnd - entriesBegin) % 8 == 0)
            {
                int count = (int)((entriesEnd - entriesBegin) / 8);
                for (int i = 0; i < count; i++)
                    AddDrop(dropped, "game.inventory.v0.StackEntry", entriesBegin + (ulong)(i * 8));
            }
        }
    }

    private static void ClearContainer(NewAgeBlob blob, string inventoryId)
    {
        if (!blob.EntityIndex.TryGetValue(inventoryId, out int inventory)) return;
        if (!blob.TryOwnerRow("game.inventory.v1.ContainerComponent", inventory, out _)) return;

        int current = blob.OwnerRow("game.inventory.v1.ContainerComponent", inventory);
        var table = blob.Require("game.inventory.v1.ContainerComponent");
        ulong rowAt = (ulong)(table.Start - NewAgeBlob.HeaderLength + current * table.RowLength);
        blob.WriteData(rowAt, BitConverter.GetBytes(None));
        blob.WriteData(rowAt + 8, BitConverter.GetBytes(None));
        blob.WriteData(rowAt + 16, BitConverter.GetBytes(None));
        blob.WriteData(rowAt + 24, BitConverter.GetBytes(None));
        ItemAdder.UpdateContainerData(blob, inventory);
    }

    private static void RemoveOwnerListEntries(NewAgeBlob blob, HashSet<string> items)
    {
        foreach (var name in new[]
        {
            "game.v0.IsCurrentOwnerComponent",
            "game.v0.IsLatestOwnerComponent",
            "game.v0.IsOriginalOwnerComponent"
        })
        {
            if (!blob.ByName.TryGetValue(name, out var table)) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                var fields = blob.Row(name, row);
                ulong begin = BinaryUtil.U64(fields, 0);
                ulong end = BinaryUtil.U64(fields, 8);
                if (begin == None || end <= begin || (end - begin) % 8 != 0) continue;
                int count = (int)((end - begin) / 8);
                var list = blob.ReadData(begin, count * 8);
                var kept = new List<byte>();
                for (int i = 0; i < count; i++)
                {
                    ulong pointer = BinaryUtil.U64(list, i * 8);
                    string id = new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText();
                    if (items.Contains(id)) continue;
                    kept.AddRange(BitConverter.GetBytes(pointer));
                }
                if (kept.Count == count * 8) continue;
                ulong at = kept.Count == 0 ? None : blob.Append(kept.ToArray());
                int current = row;
                ulong rowAt = (ulong)(blob.Require(name).Start - NewAgeBlob.HeaderLength + current * blob.Require(name).RowLength);
                blob.WriteData(rowAt, BitConverter.GetBytes(at));
                blob.WriteData(rowAt + 8, BitConverter.GetBytes(kept.Count == 0 ? None : at + (ulong)kept.Count));
            }
        }
    }

    private static void ClearStackReferences(NewAgeBlob blob, HashSet<string> removed)
    {
        if (!blob.ByName.TryGetValue("game.inventory.v0.Stack", out var stacks)) return;
        for (int row = 0; row < stacks.RowCount; row++)
        {
            var data = blob.Row(stacks.Name, row);
            ulong begin = BinaryUtil.U64(data, 0);
            ulong end = BinaryUtil.U64(data, 8);
            if (begin == None || end <= begin || (end - begin) % 8 != 0) continue;
            int count = (int)((end - begin) / 8);
            for (int i = 0; i < count; i++)
            {
                ulong pointer = BinaryUtil.U64(blob.ReadData(begin + (ulong)(i * 8), 8), 0);
                if (pointer == 0 || pointer == None || pointer + 16 > blob.DataSize) continue;
                string id;
                try { id = new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText(); }
                catch { continue; }
                if (!removed.Contains(id)) continue;
                blob.WriteData(begin + (ulong)(i * 8), BitConverter.GetBytes(None));
            }
        }
    }

    private static void ClearMemberInventoryReferences(NewAgeBlob blob, HashSet<string> removed)
    {
        if (!blob.ByName.TryGetValue("game.inventory.v0.MemberData", out var members)) return;
        for (int row = 0; row < members.RowCount; row++)
        {
            var data = blob.Row(members.Name, row);
            ulong pointer = BinaryUtil.U64(data, 0);
            if (pointer == 0 || pointer == None || pointer + 16 > blob.DataSize) continue;
            string id;
            try { id = new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText(); }
            catch { continue; }
            if (!removed.Contains(id)) continue;
            ulong rowAt = (ulong)(members.Start - NewAgeBlob.HeaderLength + row * members.RowLength);
            blob.WriteData(rowAt, BitConverter.GetBytes(None));
        }
    }

    private static void ClearSlotReferences(NewAgeBlob blob, HashSet<string> removed)
    {
        if (!blob.ByName.TryGetValue("game.inventory.v0.ContainerSlotData", out var slots)) return;
        for (int row = 0; row < slots.RowCount; row++)
        {
            var data = blob.Row(slots.Name, row);
            ulong pointer = BinaryUtil.U64(data, 0);
            if (pointer == 0 || pointer == None || pointer + 16 > blob.DataSize) continue;
            string id;
            try { id = new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText(); }
            catch { continue; }
            if (!removed.Contains(id)) continue;
            ulong rowAt = (ulong)(slots.Start - NewAgeBlob.HeaderLength + row * slots.RowLength);
            blob.WriteData(rowAt, BitConverter.GetBytes(None));
        }
    }

    private static void ClearHotbarReferences(NewAgeBlob blob, HashSet<string> removed)
    {
        if (!blob.ByName.TryGetValue("game.hotbar.v2.Slot", out var slots)) return;
        for (int row = 0; row < slots.RowCount; row++)
        {
            var data = blob.Row(slots.Name, row);
            if (data.Length < 40) continue;
            ulong pointer = BinaryUtil.U64(data, 32);
            if (pointer == 0 || pointer == None || pointer + 16 > blob.DataSize) continue;
            string id;
            try { id = new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText(); }
            catch { continue; }
            if (!removed.Contains(id)) continue;
            ulong rowAt = (ulong)(slots.Start - NewAgeBlob.HeaderLength + row * slots.RowLength);
            blob.WriteData(rowAt + 32, BitConverter.GetBytes(None));
        }
    }

    private static void ForgetUnreferencedGuids(NewAgeBlob blob, HashSet<string> removed)
    {
        var guids = removed.Select(ParseGuid).ToList();
        var targets = new Dictionary<ulong, ulong>();
        foreach (ulong site in blob.LivePointerSites())
        {
            if (site + 8 > blob.DataSize) continue;
            ulong value = BinaryUtil.U64(blob.Bytes, NewAgeBlob.HeaderLength + (int)site);
            if (value < blob.DataSize) targets.TryAdd(value, site);
        }
        int length = (int)blob.DataSize;
        for (int i = 0; i + 16 <= length; i++)
        {
            var slice = blob.Bytes.AsSpan(NewAgeBlob.HeaderLength + i, 16).ToArray();
            if (!guids.Any(guid => slice.AsSpan().SequenceEqual(guid))) continue;
            if (targets.TryGetValue((ulong)i, out ulong site))
                throw new SaveFormatException($"A removed item GUID at {i} is still referenced from {site}, so the save was not kept.");
            blob.ClearGuid((ulong)i, slice);
        }
    }

    private static void RefuseLeftoverReferences(LsfDocument globals, NewAgeBlob blob, HashSet<string> removed)
    {
        foreach (var id in removed)
        {
            if (blob.EntityIndex.ContainsKey(id))
                throw new SaveFormatException("A removed item is still in the save, so the save was not kept.");
        }

        var root = globals.FindRoot("NewAge");
        var scratch = root == null ? null : globals.FindAttribute(root, "NewAge");
        foreach (var attr in globals.Attributes)
        {
            if (scratch != null && ReferenceEquals(attr, scratch)) continue;
            foreach (var id in removed)
            {
                if (ContainsGuid(attr.Value, id))
                    throw new SaveFormatException("A removed item is still named in the save, so the save was not kept.");
            }
        }
    }

    private static bool ContainsGuid(byte[] value, string id)
    {
        var guid = ParseGuid(id);
        if (value.Length >= 16)
        {
            for (int i = 0; i + 16 <= value.Length; i++)
            {
                if (value.AsSpan(i, 16).SequenceEqual(guid)) return true;
            }
        }
        if (value.Length is > 0 and < 80)
        {
            string text = System.Text.Encoding.UTF8.GetString(value);
            if (text.Contains(id, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static List<string> InventoriesOwnedBy(NewAgeBlob blob, string ownerId)
    {
        var result = new List<string>();
        if (!blob.ByName.TryGetValue("game.inventory.v1.IsOwnedComponent", out var table) || table.Owners == null)
            return result;
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong pointer = blob.ReadU64(table.Name, row, 0);
            string owner = new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText();
            if (owner.Equals(ownerId, StringComparison.OrdinalIgnoreCase))
                result.Add(blob.Entities[table.Owners[row]].ToText());
        }
        return result;
    }

    private static List<string> ContainerItems(NewAgeBlob blob, int row)
    {
        var items = new List<string>();
        foreach (var slotAt in ContainerSlots(blob, row))
        {
            var slot = blob.ReadData(slotAt, 16);
            items.Add(new LarianGuid(blob.ReadData(BinaryUtil.U64(slot, 0), 16).ToArray()).ToText());
        }
        return items;
    }

    private static List<ulong> ContainerSlots(NewAgeBlob blob, int row)
    {
        var slots = new List<ulong>();
        var container = blob.Row("game.inventory.v1.ContainerComponent", row);
        ulong begin = BinaryUtil.U64(container, 16);
        ulong end = BinaryUtil.U64(container, 24);
        if (begin == None || end <= begin || (end - begin) % 8 != 0) return slots;
        int count = (int)((end - begin) / 8);
        var values = blob.ReadData(begin, count * 8);
        for (int i = 0; i < count; i++)
            slots.Add(BinaryUtil.U64(values, i * 8));
        return slots;
    }

    private static void AddDrop(Dictionary<string, HashSet<ulong>> dropped, string table, ulong offset)
    {
        if (!dropped.TryGetValue(table, out var set))
        {
            set = new HashSet<ulong>();
            dropped[table] = set;
        }
        set.Add(offset);
    }

    private static byte[] ParseGuid(string id) => LarianGuid.Parse(id).Bytes;
}
