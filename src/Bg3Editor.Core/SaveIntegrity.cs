namespace Bg3Editor.Core;

/// <summary>
/// Refuses a packed save when experience, icon lengths, pack counters, or a
/// new item's factory record no longer match the save the edit started from.
/// </summary>
public static class SaveIntegrity
{
    public static Snapshot Capture(NewAgeBlob blob)
    {
        var experience = new Dictionary<string, (uint First, uint Second)>(StringComparer.OrdinalIgnoreCase);
        if (blob.ByName.TryGetValue("game.experience.v0.ExperienceComponent", out var xp) && xp.Owners != null)
        {
            for (int row = 0; row < xp.RowCount; row++)
            {
                string id = blob.Entities[xp.Owners[row]].ToText();
                experience[id] = (blob.ReadU32(xp.Name, row, 0), blob.ReadU32(xp.Name, row, 4));
            }
        }

        var icons = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        if (blob.ByName.TryGetValue("game.visual.v5.GameObjectVisualComponent", out var visual) && visual.Owners != null)
        {
            for (int row = 0; row < visual.RowCount; row++)
            {
                if (visual.RowLength < 44) continue;
                string id = blob.Entities[visual.Owners[row]].ToText();
                icons[id] = blob.ReadU32(visual.Name, row, 40);
            }
        }

        var iconRecords = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        if (blob.ByName.TryGetValue("game.icons.v2.Component", out var iconTable) && iconTable.Owners != null)
        {
            for (int row = 0; row < iconTable.RowCount; row++)
            {
                uint? length = IconRecordLength(blob, row);
                if (length == null) continue;
                iconRecords[blob.Entities[iconTable.Owners[row]].ToText()] = length.Value;
            }
        }

        return new Snapshot(
            blob.Entities.Select(id => id.ToText()).ToHashSet(StringComparer.OrdinalIgnoreCase),
            experience,
            icons,
            iconRecords,
            blob.OwnerListKeys(),
            blob.IdentifierReferences(),
            blob.Entities.Count,
            RowsOf(blob.IdentifierReferenceRows()),
            blob.HeapPairs(),
            blob.DataSize);
    }

    private static Dictionary<string, int> RowsOf(Dictionary<string, (string Guid, int Row)> references)
    {
        var rows = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in references)
            rows[pair.Key] = pair.Value.Row;
        return rows;
    }

    /// <summary>True for a reference stored on an item or inventory whose placement "Equip it for me" changed.</summary>
    private static bool EquipKey(string key, HashSet<string> touched)
    {
        var parts = key.Split('|');
        string owner = parts[0] == "row" && parts.Length > 2 ? parts[2] : parts.Length > 1 ? parts[1] : "";
        return touched.Contains(owner);
    }

    public static void Verify(Snapshot before, LsfDocument globals, NewAgeBlob blob, SaveEditRequest? edits)
    {
        var xpEdited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (edits != null)
        {
            foreach (var edit in edits.Characters)
            {
                if (edit.Experience is int) xpEdited.Add(edit.EntityId);
            }
        }

        blob.VerifyOwnerLists();
        InventoryGuard.RequireOwnedInventories(blob);
        globals.RequireUniqueStatusHandles();
        // Adding an item must leave every existing owner list naming the same packs.
        // A removal can drop a pack, so that check runs only when no entity was removed.
        if (before.Entities.All(blob.EntityIndex.ContainsKey))
        {
            var afterOwners = blob.OwnerListKeys();
            foreach (var pair in before.OwnerLists)
            {
                if (!afterOwners.TryGetValue(pair.Key, out string? now) || now != pair.Value)
                    throw new SaveFormatException("An inventory owner list changed while the save was packed, so the save was not kept.");
            }

            var afterReferences = blob.IdentifierReferenceRows();
            int added = blob.Entities.Count - before.EntityCount;
            foreach (var pair in before.IdentifierReferences)
            {
                if (edits != null && edits.EquipTouched.Count > 0)
                {
                    if (EquipKey(pair.Key, edits.EquipTouched)) continue;
                    // A member record (stored without an owner) that moved between that character's equipment and bags.
                    if (pair.Key.StartsWith("row|game.inventory.v0.MemberData|", StringComparison.Ordinal)
                        && edits.EquipTouched.Contains(pair.Value)
                        && afterReferences.TryGetValue(pair.Key, out var moved) && edits.EquipTouched.Contains(moved.Guid)) continue;
                }
                if (!afterReferences.TryGetValue(pair.Key, out var now) || !now.Guid.Equals(pair.Value, StringComparison.OrdinalIgnoreCase))
                    throw new SaveFormatException("An entity reference changed while the save was packed, so the save was not kept.");
                if (!before.IdentifierRows.TryGetValue(pair.Key, out int oldRow))
                    throw new SaveFormatException("An entity reference changed while the save was packed, so the save was not kept.");
                int expected = oldRow < before.EntityCount ? oldRow : oldRow + added;
                if (now.Row != expected)
                    throw new SaveFormatException("An entity reference changed while the save was packed, so the save was not kept.");
            }

            VerifyHeapPairs(before, blob);
        }

        if (blob.ByName.TryGetValue("game.experience.v0.ExperienceComponent", out var xp) && xp.Owners != null)
        {
            for (int row = 0; row < xp.RowCount; row++)
            {
                string id = blob.Entities[xp.Owners[row]].ToText();
                uint first = blob.ReadU32(xp.Name, row, 0);
                uint second = blob.ReadU32(xp.Name, row, 4);
                if (xpEdited.Contains(id))
                {
                    int wanted = edits!.Characters.First(edit => edit.EntityId.Equals(id, StringComparison.OrdinalIgnoreCase)).Experience!.Value;
                    if (first != (uint)wanted || second != (uint)wanted)
                        throw new SaveFormatException("An experience edit was not written, so the save was not kept.");
                    continue;
                }
                if (!before.Experience.TryGetValue(id, out var old)) continue;
                if (first != old.First || second != old.Second)
                    throw new SaveFormatException("A character's experience changed while the save was packed, so the save was not kept.");
            }
        }

        if (blob.ByName.TryGetValue("game.visual.v5.GameObjectVisualComponent", out var visual) && visual.Owners != null)
        {
            for (int row = 0; row < visual.RowCount; row++)
            {
                if (visual.RowLength < 44) continue;
                string id = blob.Entities[visual.Owners[row]].ToText();
                uint length = blob.ReadU32(visual.Name, row, 40);
                if (length > 120)
                    throw new SaveFormatException("An icon length was rewritten while the save was packed, so the save was not kept.");
                if (before.Entities.Contains(id))
                {
                    if (before.IconLengths.TryGetValue(id, out uint old) && old != length)
                        throw new SaveFormatException("An existing icon length changed while the save was packed, so the save was not kept.");
                    continue;
                }

                if (length == 0) continue;
                string text = ReadIcon(blob, blob.ReadU64(visual.Name, row, 32), length);
                if (text.Length != (int)length || text.Contains('\0'))
                    throw new SaveFormatException("A new item's icon length counts the trailing zero, so the save was not kept.");
            }
        }

        if (blob.ByName.TryGetValue("game.icons.v2.Component", out var iconTable) && iconTable.Owners != null)
        {
            for (int row = 0; row < iconTable.RowCount; row++)
            {
                string id = blob.Entities[iconTable.Owners[row]].ToText();
                uint? length = IconRecordLength(blob, row);
                if (length == null) continue;
                if (length > 120)
                    throw new SaveFormatException("An icon length was rewritten while the save was packed, so the save was not kept.");
                if (before.Entities.Contains(id) && before.IconRecordLengths.TryGetValue(id, out uint old) && old != length)
                    throw new SaveFormatException("An existing icon length changed while the save was packed, so the save was not kept.");
            }
        }

        foreach (var item in ItemAdder.ReadFactoryItems(globals))
        {
            if (before.Entities.Contains(item.EntityId)) continue;
            // v1.0.2: the save path already ran the strict per-item check (new
            // items compared only with items that were in the save before the
            // edit) and skipped any item that failed it. Here a new item may
            // also match another new item, which is exactly the v1.0.1 check,
            // so this whole-save pass is never weaker than v1.0.1.
            try
            {
                VerifyNewItem(before.Entities, globals, blob, item);
            }
            catch (SaveFormatException)
            {
                VerifyNewItem(before.Entities, globals, blob, item, compareWithNewItems: true);
            }
        }
    }

    private static readonly Lazy<Dictionary<string, CatalogItem>> BuiltInByTemplate = new(() =>
    {
        var map = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in BuiltInItemCatalog.All)
            map.TryAdd(item.Template, item);
        return map;
    });

    /// <summary>
    /// The whole-save checks for one new item. v1.0.2 runs these for each item
    /// inside the add batch too, so an item that would fail here is skipped
    /// instead of throwing the whole save away. A new item's shape is compared
    /// with the items in the save the edit started from (items the game
    /// wrote), not with other new items, and a built-in item is classified
    /// from its library record, the same way the add itself classified it.
    /// </summary>
    internal static void VerifyNewItem(IReadOnlySet<string> beforeEntities, LsfDocument globals, NewAgeBlob blob, ItemAdder.FactoryItem item, bool compareWithNewItems = false, CatalogItem? known = null)
    {
        RequireProjectile(globals, item);
        RequireSameStatsFactory(globals, item);
        RequireNewStackId(blob, item.EntityId);
        RequireNewItemContainer(blob, item.EntityId);
        RequireNewBagInventory(beforeEntities, blob, item.EntityId);
        bool stackable = blob.EntityIndex.TryGetValue(item.EntityId, out int entity)
            && blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _);
        bool ownsInventory = blob.EntityIndex.TryGetValue(item.EntityId, out int owned)
            && blob.TryOwnerRow("game.inventory.v0.OwnerComponent", owned, out _);
        CatalogItem catalog;
        if (known != null && known.Template.Equals(item.Template, StringComparison.OrdinalIgnoreCase))
        {
            catalog = known.WithStats(item.Stats, stackable);
        }
        else if (!string.IsNullOrWhiteSpace(item.Template)
            && BuiltInByTemplate.Value.TryGetValue(item.Template, out var builtIn)
            && builtIn.InventoryType == ownsInventory)
        {
            catalog = builtIn.WithStats(item.Stats, stackable);
        }
        else
        {
            catalog = new CatalogItem
            {
                Stats = item.Stats,
                Template = item.Template,
                DisplayName = item.Stats,
                Stackable = stackable,
                FromGame = true,
                Icon = IconOf(blob, item.EntityId),
                InventoryType = ownsInventory
            };
        }
        if (compareWithNewItems)
        {
            using (ItemAdder.ReferenceScope(null))
                ItemStructureCheck.RequireCarriedShape(globals, blob, item.EntityId, catalog);
        }
        else
        {
            using (ItemAdder.ReferenceScope(beforeEntities))
                ItemStructureCheck.RequireCarriedShape(globals, blob, item.EntityId, catalog);
        }
        if (blob.EntityIndex.TryGetValue(item.EntityId, out int created))
        {
            ItemStructureCheck.RequirePooledIdentity(blob, created, catalog);
            ItemStructureCheck.RequireIconTable(blob, created, item.Stats);
        }
    }

    private static void RequireNewItemContainer(NewAgeBlob blob, string entityId)
    {
        if (!blob.EntityIndex.TryGetValue(entityId, out int entity)) return;
        if (!blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out int row)) return;
        ulong memberAt = blob.ReadU64("game.inventory.v0.MemberComponent", row, 0);
        var member = blob.ReadData(memberAt, 16);
        var inventoryId = new LarianGuid(blob.ReadData(BinaryUtil.U64(member, 0), 16).ToArray()).ToText();
        if (!blob.EntityIndex.TryGetValue(inventoryId, out int inventory)) return;
        ItemStructureCheck.RequireContainerData(blob, inventory, entityId);
    }

    private static void RequireNewBagInventory(IReadOnlySet<string> beforeEntities, NewAgeBlob blob, string entityId)
    {
        if (!blob.EntityIndex.TryGetValue(entityId, out int entity)) return;
        if (!blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out int row)) return;
        var owner = blob.Row("game.inventory.v0.OwnerComponent", row);
        ulong begin = BinaryUtil.U64(owner, 0);
        ulong end = BinaryUtil.U64(owner, 8);
        if (begin == ulong.MaxValue || end <= begin || (end - begin) % 8 != 0)
            throw new SaveFormatException("A new bag has no inventory of its own, so the save was not kept.");
        int count = (int)((end - begin) / 8);
        for (int i = 0; i < count; i++)
        {
            ulong pointer = BinaryUtil.U64(blob.ReadData(begin + (ulong)(i * 8), 8), 0);
            string inventory = new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText();
            if (beforeEntities.Contains(inventory))
                throw new SaveFormatException("A new bag reused an existing inventory, so the save was not kept.");
            if (!blob.EntityIndex.ContainsKey(inventory))
                throw new SaveFormatException("A new bag's inventory is missing, so the save was not kept.");
        }
    }

    public static void VerifyFiles(string beforePath, string afterPath)
    {
        var before = Read(beforePath);
        var after = Read(afterPath);
        Verify(Capture(before.Blob), after.Globals, after.Blob, null);
    }

    private static void RequireProjectile(LsfDocument globals, ItemAdder.FactoryItem item)
    {
        var created = FindFactory(globals, item.EntityId);
        if (created == null) return;
        string createdSpell = Variable(created, "ProjectileSpell");
        foreach (var other in ItemAdder.ReadFactoryItems(globals))
        {
            if (other.EntityId.Equals(item.EntityId, StringComparison.OrdinalIgnoreCase)) continue;
            if (!other.Stats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase)) continue;
            // Several quest grenades share one stats name and still throw different projectiles.
            if (!other.Template.Equals(item.Template, StringComparison.OrdinalIgnoreCase)) continue;
            var pattern = FindFactory(globals, other.EntityId);
            if (pattern == null) continue;
            string patternSpell = Variable(pattern, "ProjectileSpell");
            if (patternSpell.Length == 0) continue;
            if (createdSpell.Length == 0 || !patternSpell.Equals(createdSpell, StringComparison.Ordinal))
                throw new SaveFormatException($"{item.Stats} kept a projectile from a different item, so the save was not kept.");
            return;
        }
    }

    private static void RequireSameStatsFactory(LsfDocument globals, ItemAdder.FactoryItem item)
    {
        var created = FindFactory(globals, item.EntityId);
        if (created == null) return;
        var createdKids = created.Children.Select(child => child.Name).ToList();
        int createdVars = CountVariables(created);
        bool sawSameStats = false;
        foreach (var other in ItemAdder.ReadFactoryItems(globals))
        {
            if (other.EntityId.Equals(item.EntityId, StringComparison.OrdinalIgnoreCase)) continue;
            if (!other.Stats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase)) continue;
            if (!other.Template.Equals(item.Template, StringComparison.OrdinalIgnoreCase)) continue;
            var pattern = FindFactory(globals, other.EntityId);
            if (pattern == null) continue;
            sawSameStats = true;
            var patternKids = pattern.Children.Select(child => child.Name).ToList();
            if (createdKids.SequenceEqual(patternKids, StringComparer.Ordinal) && createdVars == CountVariables(pattern))
                return;
        }
        if (sawSameStats)
            throw new SaveFormatException($"{item.Stats} does not have the same factory record as a real item with those stats, so the save was not kept.");
    }

    private static int CountVariables(LsfNode node)
    {
        int count = node.Name == "VariablesVariant" ? 1 : 0;
        foreach (var child in node.Children)
            count += CountVariables(child);
        return count;
    }

    private static void RequireNewStackId(NewAgeBlob blob, string entityId)
    {
        if (!blob.EntityIndex.TryGetValue(entityId, out int entity)) return;
        if (!blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out int stackRow)) return;
        bool saveHasId = false;
        if (blob.ByName.TryGetValue("game.inventory.v0.StackEntry", out var entries))
        {
            for (int row = 0; row < entries.RowCount; row++)
            {
                if (blob.ReadU32(entries.Name, row, 0) != 0) { saveHasId = true; break; }
            }
        }
        if (!saveHasId) return;

        ulong stackAt = blob.ReadU64("game.inventory.v0.NewStackComponent", stackRow, 0);
        var stack = blob.ReadData(stackAt, 32);
        ulong begin = BinaryUtil.U64(stack, 16);
        ulong end = BinaryUtil.U64(stack, 24);
        if (end <= begin) return;
        int count = (int)((end - begin) / 8);
        for (int i = 0; i < count; i++)
        {
            var entry = blob.ReadData(begin + (ulong)(i * 8), 8);
            if (BinaryUtil.U32(entry, 0) == 0)
                throw new SaveFormatException("A new stack is missing the save's stack id, so the save was not kept.");
        }
    }

    private static string IconOf(NewAgeBlob blob, string entityId)
    {
        if (!blob.EntityIndex.TryGetValue(entityId, out int entity)) return "";
        if (!blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int row)) return "";
        var visual = blob.Row("game.visual.v5.GameObjectVisualComponent", row);
        if (visual.Length < 44) return "";
        uint length = BinaryUtil.U32(visual, 40);
        if (length == 0 || length > 120) return "";
        return ReadIcon(blob, BinaryUtil.U64(visual, 32), length);
    }

    private static uint? IconRecordLength(NewAgeBlob blob, int row)
    {
        var icon = blob.Row("game.icons.v2.Component", row);
        if (icon.Length < 16) return null;
        ulong begin = BinaryUtil.U64(icon, 0);
        ulong end = BinaryUtil.U64(icon, 8);
        if (end < begin + 12 || end - begin > 200) return null;
        return BinaryUtil.U32(blob.ReadData(begin, (int)(end - begin)), 8);
    }

    private static string ReadIcon(NewAgeBlob blob, ulong at, uint length)
    {
        try { return System.Text.Encoding.ASCII.GetString(blob.ReadData(at, (int)length)); }
        catch { return ""; }
    }

    private static LsfNode? FindFactory(LsfDocument globals, string entityId)
    {
        var factory = globals.Nodes.FirstOrDefault(n => n.Name == "ItemFactory");
        var creators = factory?.Children.FirstOrDefault(c => c.Name == "Creators");
        var items = factory?.Children.FirstOrDefault(c => c.Name == "Items");
        if (creators == null || items == null) return null;
        var creatorList = creators.Children.Where(c => c.Name == "Creator").ToList();
        var itemList = items.Children.Where(c => c.Name == "Item").ToList();
        int count = Math.Min(creatorList.Count, itemList.Count);
        for (int i = 0; i < count; i++)
        {
            var entity = globals.FindAttribute(creatorList[i], "Entity");
            if (entity is { Value.Length: 16 } && new LarianGuid(entity.Value).ToText().Equals(entityId, StringComparison.OrdinalIgnoreCase))
                return itemList[i];
        }
        return null;
    }

    private static string Variable(LsfNode item, string key)
    {
        foreach (var node in Walk(item))
        {
            if (node.Name != "VariablesVariant") continue;
            if (!Text(node, "Key").Equals(key, StringComparison.Ordinal)) continue;
            return Text(node, "Value");
        }
        return "";
    }

    private static string Text(LsfNode node, string name)
    {
        var attr = node.Attributes.FirstOrDefault(a => a.Name == name);
        if (attr == null || attr.Value.Length == 0) return "";
        return System.Text.Encoding.UTF8.GetString(attr.Value).TrimEnd('\0');
    }

    private static IEnumerable<LsfNode> Walk(LsfNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        {
            foreach (var nested in Walk(child))
                yield return nested;
        }
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) Read(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }

    private static void VerifyHeapPairs(Snapshot before, NewAgeBlob blob)
    {
        blob.VerifyPackedHeapPointers();
        var after = blob.HeapPairs();
        foreach (var pair in before.HeapPairs)
        {
            if (!after.TryGetValue(pair.Key, out var now))
            {
                // Removing the last script passive clears that row to the empty
                // pointer pair. That is an edit, not a pointer that drifted.
                if (PairWasCleared(blob, pair.Key)) continue;
                throw new SaveFormatException("A heap pointer drifted off its record while the save was packed, so the save was not kept.");
            }
            bool shapeshift = pair.Key.StartsWith("game.shapeshift.v1.SharedShapeshiftComponent|", StringComparison.Ordinal);
            // Shapeshift records are a fixed size. Other arrays can grow or
            // shrink when an edit adds a passive, a resource, or an item.
            if (shapeshift && now.Length != pair.Value.Length)
                throw new SaveFormatException("A heap pointer drifted off its record while the save was packed, so the save was not kept.");
            if (pair.Value.Align == 0 && pair.Value.Length % 8 == 0 && now.Length == pair.Value.Length && now.Align != 0)
                throw new SaveFormatException("A heap pointer lost its alignment while the save was packed, so the save was not kept.");
            if (shapeshift && !SameRecord(pair.Value.Bytes, now.Bytes, before.DataSize))
                throw new SaveFormatException("A shapeshift record changed while the save was packed, so the save was not kept.");
        }
    }

    private static bool PairWasCleared(NewAgeBlob blob, string key)
    {
        string[] parts = key.Split('|');
        if (parts.Length != 4 || !int.TryParse(parts[1], out int row) || !int.TryParse(parts[3], out int off))
            return false;
        if (!blob.ByName.TryGetValue(parts[0], out var table) || row < 0 || row >= table.RowCount || off < 0 || off + 16 > table.RowLength)
            return false;
        string owner = table.Owners == null ? "#" + row : blob.Entities[table.Owners[row]].ToText();
        if (!owner.Equals(parts[2], StringComparison.OrdinalIgnoreCase)) return false;
        ulong begin = blob.ReadU64(table.Name, row, off);
        ulong end = blob.ReadU64(table.Name, row, off + 8);
        return begin == ulong.MaxValue && end == ulong.MaxValue;
    }

    private static bool SameRecord(byte[] before, byte[] after, ulong dataSize)
    {
        if (before.Length != after.Length) return false;
        var pointer = new bool[before.Length];
        for (int off = 0; off + 8 <= before.Length; off += 8)
        {
            ulong value = BinaryUtil.U64(before, off);
            if (value >= 8 && value < dataSize)
            {
                for (int i = 0; i < 8; i++) pointer[off + i] = true;
            }
        }
        for (int i = 0; i < before.Length; i++)
        {
            if (pointer[i]) continue;
            if (before[i] != after[i]) return false;
        }
        return true;
    }

    public sealed record Snapshot(
        HashSet<string> Entities,
        Dictionary<string, (uint First, uint Second)> Experience,
        Dictionary<string, uint> IconLengths,
        Dictionary<string, uint> IconRecordLengths,
        Dictionary<string, string> OwnerLists,
        Dictionary<string, string> IdentifierReferences,
        int EntityCount,
        Dictionary<string, int> IdentifierRows,
        Dictionary<string, (ulong Length, ulong Align, byte[] Bytes)> HeapPairs,
        ulong DataSize);
}
