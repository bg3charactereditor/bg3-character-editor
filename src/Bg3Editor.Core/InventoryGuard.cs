namespace Bg3Editor.Core;

/// <summary>
/// Checks that every inventory's slot list still matches the items that say they
/// are in it. A mismatch means a slot index was rewritten or reused.
/// </summary>
public static class InventoryGuard
{
    private const ulong None = ulong.MaxValue;

    public static Dictionary<string, string> SnapshotKeys(NewAgeBlob blob)
    {
        var snapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!blob.ByName.TryGetValue("game.inventory.v1.ContainerComponent", out var table) || table.Owners == null)
            return snapshot;
        for (int row = 0; row < table.RowCount; row++)
        {
            string inventory = blob.Entities[table.Owners[row]].ToText();
            snapshot[inventory] = Convert.ToHexString(ReadKeys(blob, row));
        }
        return snapshot;
    }

    public static void AssertOnlyEditedInventoriesChanged(NewAgeBlob blob, Dictionary<string, string> before, IReadOnlySet<string> edited)
    {
        var after = SnapshotKeys(blob);
        foreach (var pair in before)
        {
            if (edited.Contains(pair.Key)) continue;
            if (!after.TryGetValue(pair.Key, out string? now))
                throw new SaveFormatException("An inventory that was not edited is missing, so the save was not kept.");
            if (now != pair.Value)
                throw new SaveFormatException("An inventory that was not edited changed its slot list, so the save was not kept.");
        }
    }

    public static void Validate(NewAgeBlob blob)
    {
        using var _ = SaveTrace.Measure("inventory validate");
        blob.VerifyEntityLayout();
        blob.VerifyOwnerLists();
        RequireOwnedInventories(blob);
        RequireUniqueIconSpans(blob);
        if (!blob.ByName.TryGetValue("game.inventory.v1.ContainerComponent", out var containers) || containers.Owners == null)
            throw new SaveFormatException("This save has no inventory lists.");

        var members = ReadMembers(blob);
        var stackHolders = ReadStackHolders(blob);
        var listed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int row = 0; row < containers.RowCount; row++)
        {
            string inventory = blob.Entities[containers.Owners[row]].ToText();
            var container = blob.Row(containers.Name, row);
            ulong keysBegin = BinaryUtil.U64(container, 0);
            ulong keysEnd = BinaryUtil.U64(container, 8);
            ulong valuesBegin = BinaryUtil.U64(container, 16);
            ulong valuesEnd = BinaryUtil.U64(container, 24);
            int keyCount = Count(keysBegin, keysEnd, 2);
            int valueCount = Count(valuesBegin, valuesEnd, 8);
            if (keyCount != valueCount)
                throw new SaveFormatException("An inventory's slot list does not match its item list, so the save was not kept.");

            var keys = keyCount == 0 ? Array.Empty<byte>() : blob.ReadData(keysBegin, keyCount * 2).ToArray();
            var values = valueCount == 0 ? Array.Empty<byte>() : blob.ReadData(valuesBegin, valueCount * 8).ToArray();
            var seenKeys = new HashSet<ushort>();
            var seenItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < keyCount; i++)
            {
                ushort key = BinaryUtil.U16(keys, i * 2);
                if (!seenKeys.Add(key))
                    throw new SaveFormatException("An inventory uses the same slot twice, so the save was not kept.");
                ulong slotAt = BinaryUtil.U64(values, i * 8);
                var slot = blob.ReadData(slotAt, 16);
                string item = ReadGuid(blob, BinaryUtil.U64(slot, 0));
                if (!seenItems.Add(item))
                    throw new SaveFormatException("An inventory lists the same item twice, so the save was not kept.");
                if (!members.TryGetValue(item, out var member))
                    throw new SaveFormatException("An inventory lists an item that is not in any pack, so the save was not kept.");
                if (!member.Inventory.Equals(inventory, StringComparison.OrdinalIgnoreCase) || member.Slot != key)
                    throw new SaveFormatException("An inventory slot does not match the item stored in it, so the save was not kept.");
                listed[item] = inventory;
            }
        }

        foreach (var member in members)
        {
            if (listed.ContainsKey(member.Key)) continue;
            // A stack lists only its holder. The other copies stay in the same
            // inventory and slot, and they point at that holder.
            if (!stackHolders.TryGetValue(member.Key, out string? holder)
                || holder.Equals(member.Key, StringComparison.OrdinalIgnoreCase)
                || !listed.ContainsKey(holder)
                || !members.TryGetValue(holder, out var holderMember)
                || !holderMember.Inventory.Equals(member.Value.Inventory, StringComparison.OrdinalIgnoreCase)
                || holderMember.Slot != member.Value.Slot)
                throw new SaveFormatException("An item says it is in a pack that does not list it, so the save was not kept.");
        }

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
                int count = Count(begin, end, 8);
                if (count == 0) continue;
                var list = blob.ReadData(begin, count * 8);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < count; i++)
                {
                    string item = ReadGuid(blob, BinaryUtil.U64(list, i * 8));
                    if (!seen.Add(item))
                        throw new SaveFormatException("An owner list names the same item twice, so the save was not kept.");
                }
            }
        }
    }

    /// <summary>
    /// Each bag inventory belongs to one owner, and that inventory names the
    /// same owner back. A copied bag that still points at another bag's
    /// inventory fails this check.
    /// </summary>
    public static void RequireOwnedInventories(NewAgeBlob blob)
    {
        if (!blob.ByName.TryGetValue("game.inventory.v0.OwnerComponent", out var owners) || owners.Owners == null)
            return;

        RequireInventoryTablesAligned(blob);
        RequireUniqueInventoryData(blob);

        var claimed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int row = 0; row < owners.RowCount; row++)
        {
            string owner = blob.Entities[owners.Owners[row]].ToText();
            var data = blob.Row(owners.Name, row);
            ulong begin = BinaryUtil.U64(data, 0);
            ulong end = BinaryUtil.U64(data, 8);
            if (begin == None && end == None) continue;
            if (end < begin || (end - begin) % 8 != 0)
                throw new SaveFormatException("A bag inventory list is damaged, so the save was not kept.");
            int count = (int)((end - begin) / 8);
            for (int i = 0; i < count; i++)
            {
                ulong pointer = BinaryUtil.U64(blob.ReadData(begin + (ulong)(i * 8), 8), 0);
                string inventory = ReadGuid(blob, pointer);
                if (!claimed.TryAdd(inventory, owner))
                    throw new SaveFormatException("Two bags share the same inventory, so the save was not kept.");
                if (!blob.EntityIndex.TryGetValue(inventory, out int inventoryEntity))
                    throw new SaveFormatException("A bag inventory is missing, so the save was not kept.");
                if (!blob.TryOwnerRow("game.inventory.v1.IsOwnedComponent", inventoryEntity, out int ownedRow))
                    throw new SaveFormatException("A bag inventory has no owner, so the save was not kept.");
                string named = ReadGuid(blob, blob.ReadU64("game.inventory.v1.IsOwnedComponent", ownedRow, 0));
                if (!named.Equals(owner, StringComparison.OrdinalIgnoreCase))
                    throw new SaveFormatException("A bag inventory names a different owner, so the save was not kept.");
                if (blob.TryOwnerRow("game.v0.SaveWithComponent", inventoryEntity, out int saveRow))
                {
                    string saved = ReadGuid(blob, blob.ReadU64("game.v0.SaveWithComponent", saveRow, 0));
                    if (!saved.Equals(owner, StringComparison.OrdinalIgnoreCase))
                        throw new SaveFormatException("A bag inventory is saved with a different owner, so the save was not kept.");
                }
            }

            ulong primary = BinaryUtil.U64(data, 16);
            if (count > 0)
            {
                string primaryId = ReadGuid(blob, primary);
                bool listed = false;
                for (int i = 0; i < count; i++)
                {
                    string inventory = ReadGuid(blob, BinaryUtil.U64(blob.ReadData(begin + (ulong)(i * 8), 8), 0));
                    if (inventory.Equals(primaryId, StringComparison.OrdinalIgnoreCase)) listed = true;
                }
                if (!listed)
                    throw new SaveFormatException("A bag's main inventory is missing from its inventory list, so the save was not kept.");
            }
        }
    }

    /// <summary>
    /// Each item points at its own icon-table span. A copied item that still
    /// names another item's span is refused before the save is kept.
    /// </summary>
    public static void RequireUniqueIconSpans(NewAgeBlob blob)
    {
        if (!blob.ByName.TryGetValue("game.icons.v2.Component", out var icons)) return;
        var seen = new HashSet<ulong>();
        for (int row = 0; row < icons.RowCount; row++)
        {
            ulong begin = blob.ReadU64(icons.Name, row, 0);
            if (begin == ulong.MaxValue) continue;
            if (!seen.Add(begin))
                throw new SaveFormatException("Two items share the same icon record, so the save was not kept.");
        }
    }

    /// <summary>
    /// Inventory rows stay in step: one container, owner, type, and data row
    /// for each inventory entity.
    /// </summary>
    public static void RequireInventoryTablesAligned(NewAgeBlob blob)
    {
        int containers = RowCount(blob, "game.inventory.v1.ContainerComponent");
        if (containers < 0) return;
        foreach (var name in new[]
        {
            "game.inventory.v1.ContainerDataComponent",
            "game.inventory.v1.IsOwnedComponent",
            "game.inventory.v3.Type",
            "game.inventory.v4.DataComponent"
        })
        {
            int rows = RowCount(blob, name);
            if (rows != containers)
                throw new SaveFormatException("The inventory tables do not match, so the save was not kept.");
        }
    }

    private static void RequireUniqueInventoryData(NewAgeBlob blob)
    {
        if (!blob.ByName.TryGetValue("game.inventory.v4.DataComponent", out var table) || table.Owners == null)
            return;
        var seen = new HashSet<ulong>();
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong pointer = blob.ReadU64(table.Name, row, 0);
            if (pointer == None) continue;
            if (pointer + 8 > blob.DataSize)
                throw new SaveFormatException("An inventory data record is outside the save, so the save was not kept.");
            blob.ReadData(pointer, 8);
            if (!seen.Add(pointer))
                throw new SaveFormatException("Two inventories share the same data record, so the save was not kept.");
        }
    }

    private static int RowCount(NewAgeBlob blob, string name) =>
        blob.ByName.TryGetValue(name, out var table) ? table.RowCount : -1;

    private static Dictionary<string, (string Inventory, uint Slot)> ReadMembers(NewAgeBlob blob)
    {
        var members = new Dictionary<string, (string Inventory, uint Slot)>(StringComparer.OrdinalIgnoreCase);
        if (!blob.ByName.TryGetValue("game.inventory.v0.MemberComponent", out var table) || table.Owners == null)
            return members;
        for (int row = 0; row < table.RowCount; row++)
        {
            string item = blob.Entities[table.Owners[row]].ToText();
            ulong memberAt = blob.ReadU64(table.Name, row, 0);
            var member = blob.ReadData(memberAt, 16);
            string inventory = ReadGuid(blob, BinaryUtil.U64(member, 0));
            uint slot = BinaryUtil.U32(member, 8);
            if (!members.TryAdd(item, (inventory, slot)))
                throw new SaveFormatException("An item is in two packs at once, so the save was not kept.");
        }
        return members;
    }

    private static Dictionary<string, string> ReadStackHolders(NewAgeBlob blob)
    {
        var holders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!blob.ByName.TryGetValue("game.inventory.v0.StackMemberComponent", out var table) || table.Owners == null)
            return holders;
        for (int row = 0; row < table.RowCount; row++)
        {
            string item = blob.Entities[table.Owners[row]].ToText();
            string holder = ReadGuid(blob, blob.ReadU64(table.Name, row, 0));
            holders[item] = holder;
        }
        return holders;
    }

    private static byte[] ReadKeys(NewAgeBlob blob, int row)
    {
        var container = blob.Row("game.inventory.v1.ContainerComponent", row);
        ulong begin = BinaryUtil.U64(container, 0);
        ulong end = BinaryUtil.U64(container, 8);
        int count = Count(begin, end, 2);
        return count == 0 ? Array.Empty<byte>() : blob.ReadData(begin, count * 2).ToArray();
    }

    private static int Count(ulong begin, ulong end, int width)
    {
        if (begin == None || end == None || end <= begin) return 0;
        if ((end - begin) % (ulong)width != 0)
            throw new SaveFormatException("An inventory list has a broken length, so the save was not kept.");
        return (int)((end - begin) / (ulong)width);
    }

    private static string ReadGuid(NewAgeBlob blob, ulong pointer)
    {
        var guid = new LarianGuid(blob.ReadData(pointer, 16).ToArray());
        var ids = blob.Require("core.v0.EntityId");
        ulong start = (ulong)(ids.Start - NewAgeBlob.HeaderLength);
        ulong end = start + (ulong)ids.RowCount * 16;
        if (pointer < start || pointer + 16 > end || (pointer - start) % 16 != 0)
            throw new SaveFormatException("An inventory reference does not point into the save's identifier table, so the save was not kept.");
        return guid.ToText();
    }
}
