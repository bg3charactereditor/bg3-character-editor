using System.Text;

namespace Bg3Editor.Core;

/// <summary>
/// Refuses a newly added item when its components or factory record do not match
/// a real item of the same kind.
/// </summary>
public static class ItemStructureCheck
{
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "game.inventory.v0.WieldingComponent",
        "game.inventory.v0.WieldedComponent",
        "game.item.v0.IsStoryItemComponent",
        "game.inventory.v0.NewStackComponent",
        "game.inventory.v0.StackMemberComponent"
    };

    public static void Verify(LsfDocument globals, NewAgeBlob blob, string newEntityId, string patternEntityId, CatalogItem item, bool stacked, int amount = 1, string? factoryPatternEntityId = null)
    {
        if (!blob.EntityIndex.TryGetValue(newEntityId, out int created))
            throw new SaveFormatException($"{item.DisplayName} was not written, so the save was not kept.");
        if (!blob.EntityIndex.TryGetValue(patternEntityId, out int pattern))
            throw new SaveFormatException($"{item.DisplayName} has no real item to compare against, so the save was not kept.");

        var expected = Components(blob, pattern);
        expected.ExceptWith(Ignored);
        expected.Add("game.inventory.v0.MemberComponent");
        if (!stacked && blob.ByName.ContainsKey("game.v0.OwnedAsLootComponent"))
            expected.Add("game.v0.OwnedAsLootComponent");
        if (stacked)
        {
            expected.Add("game.inventory.v0.NewStackComponent");
            expected.Add("game.inventory.v0.StackMemberComponent");
        }

        var actual = Components(blob, created);
        // Carried shields keep InventoryItemDataPopulated. A newly spawned shield does not.
        if (ItemKind.Of(item) == "shield")
        {
            expected.Remove("game.v0.InventoryItemDataPopulatedComponent");
            actual.Remove("game.v0.InventoryItemDataPopulatedComponent");
        }
        if (!expected.SetEquals(actual))
        {
            var missing = expected.Except(actual).OrderBy(n => n, StringComparer.Ordinal);
            var extra = actual.Except(expected).OrderBy(n => n, StringComparer.Ordinal);
            throw new SaveFormatException(
                $"{item.DisplayName} does not match a real item of the same kind. Missing: {Join(missing)}. Extra: {Join(extra)}.");
        }

        RequireCompatiblePattern(globals, blob, pattern, item);
        RequireCopiedFlags(blob, created, pattern, item.DisplayName);
        RequireTemplate(blob, created, "game.templates.v0.TemplateComponent", item.Template, item.DisplayName);
        RequireTemplate(blob, created, "game.visual.v5.GameObjectVisualComponent", item.Template, item.DisplayName);
        RequireFactory(globals, newEntityId, factoryPatternEntityId ?? patternEntityId, item);
        RequireInventory(blob, created, item.DisplayName);
        RequireIdentifierRow(blob, newEntityId, item.DisplayName);
        RequireIconLength(blob, created, item);
        RequirePooledIdentity(blob, created, item);
        using (SaveTrace.Measure("verify: same stats factory"))
            RequireSameStatsFactory(globals, newEntityId, item);
        using (SaveTrace.Measure("verify: carried shape"))
            RequireCarriedShape(globals, blob, newEntityId, item);
        if (stacked) RequireStack(blob, created, amount, item.DisplayName);
        using (SaveTrace.Measure("verify: entity layout"))
            blob.VerifyEntityLayout();
    }

    public static void VerifyLibrary(LsfDocument globals, NewAgeBlob blob, string newEntityId, ItemLibraryRecord library, CatalogItem item, bool stacked, int amount = 1)
    {
        if (!blob.EntityIndex.TryGetValue(newEntityId, out int created))
            throw new SaveFormatException($"{item.DisplayName} was not written, so the save was not kept.");
        if (!library.Kind.Equals(ItemKind.Of(item), StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{item.DisplayName} was checked against a library record for a different kind, so the save was not kept.");
        if (ItemKind.IsGold(item) && !library.Kind.Equals("gold", StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{item.DisplayName} was not checked against the gold library record, so the save was not kept.");
        if (ItemKind.IsTool(item) && !library.Kind.Equals("tool", StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{item.DisplayName} was not checked against the tool library record, so the save was not kept.");

        var expected = library.Components.ToHashSet(StringComparer.Ordinal);
        expected.ExceptWith(Ignored);
        expected.Add("game.inventory.v0.MemberComponent");
        if (!stacked && blob.ByName.ContainsKey("game.v0.OwnedAsLootComponent"))
            expected.Add("game.v0.OwnedAsLootComponent");
        if (stacked)
        {
            expected.Add("game.inventory.v0.NewStackComponent");
            expected.Add("game.inventory.v0.StackMemberComponent");
        }

        var actual = Components(blob, created);
        if (!expected.SetEquals(actual))
        {
            var missing = expected.Except(actual).OrderBy(n => n, StringComparer.Ordinal);
            var extra = actual.Except(expected).OrderBy(n => n, StringComparer.Ordinal);
            throw new SaveFormatException(
                $"{item.DisplayName} does not match the library record for this kind. Missing: {Join(missing)}. Extra: {Join(extra)}.");
        }

        RequireLibraryFlags(blob, created, library, item.DisplayName);
        RequireTemplate(blob, created, "game.templates.v0.TemplateComponent", item.Template, item.DisplayName);
        RequireTemplate(blob, created, "game.visual.v5.GameObjectVisualComponent", item.Template, item.DisplayName);
        RequireLibraryFactory(globals, newEntityId, library, item);
        RequireInventory(blob, created, item.DisplayName);
        RequireIdentifierRow(blob, newEntityId, item.DisplayName);
        RequireIconLength(blob, created, item);
        RequirePooledIdentity(blob, created, item);
        // A verified spawn keeps the factory the game wrote for that template.
        // A played save can already hold the same stats on a different factory.
        if (!library.Kind.StartsWith("verified-", StringComparison.OrdinalIgnoreCase))
            RequireSameStatsFactory(globals, newEntityId, item);
        RequireCarriedShape(globals, blob, newEntityId, item);
        if (stacked) RequireStack(blob, created, amount, item.DisplayName);
        blob.VerifyEntityLayout();
    }

    /// <summary>
    /// A new item whose template or icon was not already in the save must use
    /// the same packed strings the game writes: one template copy shared by the
    /// template and visual records, and one icon copy shared by the icon and
    /// visual records.
    /// </summary>
    public static void RequirePooledIdentity(NewAgeBlob blob, int created, CatalogItem item)
    {
        if (!blob.TryOwnerRow("game.templates.v0.TemplateComponent", created, out int templateRow)) return;
        if (!blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", created, out int visualRow)) return;
        var template = blob.Row("game.templates.v0.TemplateComponent", templateRow);
        var visual = blob.Row("game.visual.v5.GameObjectVisualComponent", visualRow);
        if (template.Length < 12 || visual.Length < 44) return;
        ulong templateAt = BinaryUtil.U64(template, 0);
        ulong visualTemplateAt = BinaryUtil.U64(visual, 0);
        string templateText = ReadIconText(blob, templateAt, BinaryUtil.U32(template, 8));
        string visualTemplateText = ReadIconText(blob, visualTemplateAt, BinaryUtil.U32(visual, 8));
        if (templateText.Equals(visualTemplateText, StringComparison.OrdinalIgnoreCase) && templateAt != visualTemplateAt)
            throw new SaveFormatException($"{item.DisplayName} does not share the save's template string, so the save was not kept.");
        if (templateText.Equals(visualTemplateText, StringComparison.OrdinalIgnoreCase) && !TemplateSitsInPool(blob, templateAt))
            throw new SaveFormatException($"{item.DisplayName} template is outside the save's template pool, so the save was not kept.");

        if (!blob.TryOwnerRow("game.icons.v2.Component", created, out int iconRow)) return;
        var icon = blob.Row("game.icons.v2.Component", iconRow);
        if (icon.Length < 16) return;
        ulong begin = BinaryUtil.U64(icon, 0);
        ulong end = BinaryUtil.U64(icon, 8);
        if (end < begin + 12 || end - begin > 200) return;
        var record = blob.ReadData(begin, (int)(end - begin));
        ulong iconAt = BinaryUtil.U64(record, 0);
        uint iconLength = BinaryUtil.U32(record, 8);
        ulong visualIconAt = BinaryUtil.U64(visual, 32);
        uint visualIconLength = BinaryUtil.U32(visual, 40);
        string iconText = ReadIconText(blob, iconAt, iconLength);
        string visualIconText = ReadIconText(blob, visualIconAt, visualIconLength);
        if (iconText.Equals(visualIconText, StringComparison.Ordinal) && iconAt != visualIconAt)
            throw new SaveFormatException($"{item.DisplayName} does not share the save's icon string, so the save was not kept.");
        RequireIconTable(blob, created, item.DisplayName);
    }

    /// <summary>
    /// Game saves keep a copy of every item icon record in game.icons.v1.Icon.
    /// A new record that is missing from that table hangs the loader.
    /// </summary>
    public static void RequireIconTable(NewAgeBlob blob, int created, string displayName)
    {
        if (!blob.ByName.TryGetValue("game.icons.v1.Icon", out var table) || table.RowLength < 24) return;
        if (!blob.TryOwnerRow("game.icons.v2.Component", created, out int iconRow)) return;
        var icon = blob.Row("game.icons.v2.Component", iconRow);
        if (icon.Length < 16) return;
        ulong begin = BinaryUtil.U64(icon, 0);
        ulong end = BinaryUtil.U64(icon, 8);
        if (end < begin + 24 || end - begin > 200) return;
        ulong tableStart = (ulong)(table.Start - NewAgeBlob.HeaderLength);
        ulong tableEnd = tableStart + (ulong)(table.RowCount * table.RowLength);
        ulong span = end - begin;
        if (begin >= tableStart && end <= tableEnd && span % (ulong)table.RowLength == 0 && (begin - tableStart) % (ulong)table.RowLength == 0)
        {
            bool matched = true;
            for (ulong at = begin; at < end; at += (ulong)table.RowLength)
            {
                int row = (int)((at - tableStart) / (ulong)table.RowLength);
                if (!blob.ReadData(at, table.RowLength).SequenceEqual(blob.Row(table.Name, row)))
                    matched = false;
            }
            if (matched)
            {
                int users = 0;
                var icons = blob.Require("game.icons.v2.Component");
                for (int i = 0; i < icons.RowCount; i++)
                {
                    if (BinaryUtil.U64(blob.Row(icons.Name, i), 0) == begin) users++;
                }
                if (users > 1)
                    throw new SaveFormatException($"{displayName} shares an icon record with another item, so the save was not kept.");
                return;
            }
        }
        throw new SaveFormatException($"{displayName} icon is missing from the save's icon table, so the save was not kept.");
    }

    private static bool TemplateSitsInPool(NewAgeBlob blob, ulong at)
    {
        bool neighbor = false;
        int seen = 0;
        foreach (var tableName in new[] { "game.templates.v0.TemplateComponent", "game.visual.v5.GameObjectVisualComponent" })
        {
            if (!blob.ByName.TryGetValue(tableName, out var table)) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                var data = blob.Row(tableName, row);
                if (data.Length < 12 || BinaryUtil.U32(data, 8) != 36) continue;
                seen++;
                ulong ptr = BinaryUtil.U64(data, 0);
                if (ptr != at && (ptr + 36 == at || at + 36 == ptr)) neighbor = true;
            }
        }
        return seen <= 1 || neighbor;
    }

    /// <summary>
    /// A new item must match a carried item of the same kind, or the library
    /// record captured from a game-made item of that kind.
    /// </summary>
    public static void RequireCarriedShape(LsfDocument globals, NewAgeBlob blob, string newEntityId, CatalogItem item)
    {
        if (!blob.EntityIndex.TryGetValue(newEntityId, out int created))
            throw new SaveFormatException($"{item.DisplayName} was not written, so the save was not kept.");
        // A game-made spawn can use CanShootThrough, Health, Use, or Participant
        // bytes that differ from the library record and from a carried copy.
        if (ItemComponentAlign.Matches(blob, created, item.Template))
            return;

        string wantedKind = ItemKind.Of(item);
        bool sawSameStats = false;
        bool sawSameKind = false;
        var kindMatches = new List<int>();
        foreach (var other in ItemAdder.ReadFactoryItems(globals))
        {
            if (other.EntityId.Equals(newEntityId, StringComparison.OrdinalIgnoreCase)) continue;
            // v1.0.2: inside a batch, compare only with items the game wrote.
            if (!ItemAdder.IsReferenceItem(other.EntityId)) continue;
            if (!blob.EntityIndex.TryGetValue(other.EntityId, out int entity)) continue;
            if (!blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _)) continue;
            if (blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            if (other.Stats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase))
            {
                bool otherOwnsInventory = blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _);
                if (ItemKind.IsContainer(item) != otherOwnsInventory) continue;
                sawSameStats = true;
                if (ShapeMatches(blob, created, entity, item))
                    return;
                continue;
            }
            string icon = ReadIcon(blob, entity);
            string otherKind = blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _)
                ? "container"
                : ItemKind.Of(other.Stats, "", "", icon);
            if (!CompatibleKind(wantedKind, otherKind)) continue;
            sawSameKind = true;
            kindMatches.Add(entity);
        }

        if (MatchesLibrary(blob, created, item))
            return;
        if (sawSameStats)
            throw new SaveFormatException($"{item.DisplayName} does not match a carried item of the same kind, so the save was not kept.");
        foreach (int entity in kindMatches)
        {
            if (ShapeMatches(blob, created, entity, item))
                return;
        }
        if (sawSameKind)
            throw new SaveFormatException($"{item.DisplayName} does not match a carried item of the same kind, so the save was not kept.");
    }

    /// <summary>
    /// A library record captured from a game-made spawn is a valid shape even
    /// when a carried item of the same kind uses different flag bytes.
    /// </summary>
    private static bool MatchesLibrary(NewAgeBlob blob, int created, CatalogItem item)
    {
        string wanted = ItemKind.Of(item);
        // The container library record is the game-made backpack. A pouch,
        // sack, or key ring has to match a real carried container instead.
        if (wanted.Equals("container", StringComparison.OrdinalIgnoreCase)
            && !ItemKind.ContainerFamily(item).Equals("backpack", StringComparison.OrdinalIgnoreCase))
            return false;
        var exact = ItemLibrary.Find(wanted);
        if (exact != null && MatchesLibraryRecord(blob, created, exact))
            return true;
        if (exact != null) return false;
        foreach (var library in ItemLibrary.Active.Records)
        {
            if (!CompatibleKind(wanted, library.Kind)) continue;
            if (MatchesLibraryRecord(blob, created, library)) return true;
        }
        return false;
    }

    private static bool MatchesLibraryRecord(NewAgeBlob blob, int created, ItemLibraryRecord library)
    {
        bool stacked = blob.TryOwnerRow("game.inventory.v0.NewStackComponent", created, out _);
        var expected = library.Components.ToHashSet(StringComparer.Ordinal);
        expected.ExceptWith(Ignored);
        expected.Add("game.inventory.v0.MemberComponent");
        if (!stacked && blob.ByName.ContainsKey("game.v0.OwnedAsLootComponent"))
            expected.Add("game.v0.OwnedAsLootComponent");
        if (stacked)
        {
            expected.Add("game.inventory.v0.NewStackComponent");
            expected.Add("game.inventory.v0.StackMemberComponent");
        }
        if (!expected.SetEquals(Components(blob, created))) return false;
        foreach (var flag in library.Flags)
        {
            if (!blob.TryOwnerRow(flag.Key, created, out int row)) return false;
            if (!blob.Row(flag.Key, row).SequenceEqual(Convert.FromHexString(flag.Value))) return false;
        }
        return true;
    }

    /// <summary>
    /// A save check sees only the stats name and icon. A named weapon such as
    /// the Duergar King's Knife then classifies as a melee weapon, while a
    /// carried shortsword classifies as a shortsword. Those two still describe
    /// the same kind of item.
    /// </summary>
    private static bool CompatibleKind(string wanted, string other)
    {
        if (wanted.Equals(other, StringComparison.OrdinalIgnoreCase)) return true;
        if (wanted.Equals("weapon-melee", StringComparison.OrdinalIgnoreCase))
            return other.StartsWith("weapon-", StringComparison.OrdinalIgnoreCase) && !IsRangedWeapon(other);
        if (wanted.Equals("weapon-ranged", StringComparison.OrdinalIgnoreCase))
            return IsRangedWeapon(other);
        if (wanted.Equals("armor", StringComparison.OrdinalIgnoreCase))
            return other.StartsWith("armor-", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static bool IsRangedWeapon(string kind) =>
        kind is "weapon-ranged" or "weapon-longbow" or "weapon-shortbow" or "weapon-lightcrossbow"
            or "weapon-heavycrossbow" or "weapon-handcrossbow" or "weapon-crossbow";

    private static readonly string[] ShapeFlags =
    {
        "game.item.v0.ItemComponent",
        "game.item.v0.CanMoveComponent",
        "game.through.v0.CanSeeThroughComponent",
        "game.through.v0.CanShootThroughComponent",
        "game.v0.IsGlobalComponent",
        "game.v0.LevelIsOwnerComponent",
        "game.v0.SavegameComponent",
        "game.v0.OwnedAsLootComponent",
        "game.inventory.v0.CanBeInComponent"
    };

    private static bool ShapeMatches(NewAgeBlob blob, int created, int carried, CatalogItem item)
    {
        var createdFlags = FlagBytes(blob, created);
        var carriedFlags = FlagBytes(blob, carried);
        var createdComponents = StableComponents(blob, created);
        var carriedComponents = StableComponents(blob, carried);
        if (ItemKind.Of(item) == "shield")
        {
            createdComponents.Remove("game.v0.InventoryItemDataPopulatedComponent");
            carriedComponents.Remove("game.v0.InventoryItemDataPopulatedComponent");
        }
        // An unstacked add writes OwnedAsLoot 0 when the copied item has no loot row.
        const int loot = 7;
        if (carriedFlags[loot] == 0xFF && createdFlags[loot] == 0)
        {
            createdFlags[loot] = 0xFF;
            createdComponents.Remove("game.v0.OwnedAsLootComponent");
        }
        return createdFlags.SequenceEqual(carriedFlags) && createdComponents.SetEquals(carriedComponents);
    }

    private static byte[] FlagBytes(NewAgeBlob blob, int entity)
    {
        var bytes = new byte[ShapeFlags.Length];
        for (int i = 0; i < ShapeFlags.Length; i++)
            bytes[i] = blob.TryOwnerRow(ShapeFlags[i], entity, out int row) ? blob.Row(ShapeFlags[i], row)[0] : (byte)0xFF;
        return bytes;
    }

    private static HashSet<string> StableComponents(NewAgeBlob blob, int entity)
    {
        var names = Components(blob, entity);
        names.ExceptWith(Ignored);
        names.Remove("game.inventory.v0.MemberComponent");
        return names;
    }

    private static readonly string[] CopiedFlags =
    {
        "game.item.v0.ItemComponent",
        "game.item.v0.CanMoveComponent",
        "game.through.v0.CanSeeThroughComponent",
        "game.through.v0.CanShootThroughComponent",
        "game.v0.IsGlobalComponent",
        "game.v0.LevelIsOwnerComponent",
        "game.v0.SavegameComponent"
    };

    private static void RequireCompatiblePattern(LsfDocument globals, NewAgeBlob blob, int pattern, CatalogItem item)
    {
        string patternStats = StatsOf(globals, blob.Entities[pattern].ToText());
        string patternIcon = ReadIcon(blob, pattern);
        if (ItemKind.IsGold(patternStats, patternIcon) && !ItemKind.IsGold(item))
            throw new SaveFormatException($"{item.DisplayName} was copied from gold, so the save was not kept.");
        if (ItemKind.IsTool(item) && !ItemKind.IsTool(patternStats, patternIcon))
            throw new SaveFormatException($"{item.DisplayName} was not copied from a real tool, so the save was not kept.");
        string wantedKind = ItemKind.Of(item);
        string patternKind = blob.TryOwnerRow("game.inventory.v0.OwnerComponent", pattern, out _)
            ? "container"
            : ItemKind.Of(patternStats, "", "", patternIcon);
        if (wantedKind.Equals("container", StringComparison.OrdinalIgnoreCase)
            && !patternKind.Equals("container", StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{item.DisplayName} was copied from a different kind of item, so the save was not kept.");
        if (!wantedKind.Equals(patternKind, StringComparison.OrdinalIgnoreCase)
            && !patternStats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{item.DisplayName} was copied from a different kind of item, so the save was not kept.");
    }

    private static void RequireLibraryFlags(NewAgeBlob blob, int created, ItemLibraryRecord library, string displayName)
    {
        foreach (var table in CopiedFlags)
        {
            if (!library.Flags.TryGetValue(table, out string? hex)) continue;
            if (!blob.TryOwnerRow(table, created, out int row))
                throw new SaveFormatException($"{displayName} is missing {table} from the library record, so the save was not kept.");
            var expected = Convert.FromHexString(hex);
            if (!blob.Row(table, row).SequenceEqual(expected))
                throw new SaveFormatException($"{displayName} kept item flags from a different kind of item, so the save was not kept.");
        }
    }

    private static void RequireLibraryFactory(LsfDocument globals, string newEntityId, ItemLibraryRecord library, CatalogItem item)
    {
        var created = FindFactory(globals, newEntityId)
            ?? throw new SaveFormatException($"{item.DisplayName} is missing from the item factory, so the save was not kept.");

        string stats = (globals.ReadString(created.Item, "Stats") ?? "").TrimEnd('\0');
        if (!stats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{item.DisplayName} does not carry the chosen stats name, so the save was not kept.");

        var templateAttr = globals.FindAttribute(created.Item, "CurrentTemplate");
        string template = templateAttr is { Value.Length: 16 } ? new LarianGuid(templateAttr.Value).ToText() : "";
        if (!template.Equals(Normalize(item.Template), StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{item.DisplayName} does not carry the chosen template in the item factory, so the save was not kept.");

        var createdKids = created.Item.Children.Select(c => c.Name).ToList();
        if (!createdKids.SequenceEqual(library.FactoryChildren, StringComparer.Ordinal))
            throw new SaveFormatException($"{item.DisplayName} does not have the same factory sections as the library record, so the save was not kept.");

        if (VariableCount(created.Item) != library.VariableCount)
            throw new SaveFormatException($"{item.DisplayName} kept script variables from a different kind of item, so the save was not kept.");
    }

    private static void RequireCopiedFlags(NewAgeBlob blob, int created, int pattern, string displayName)
    {
        foreach (var table in CopiedFlags)
        {
            bool createdHas = blob.TryOwnerRow(table, created, out int createdRow);
            bool patternHas = blob.TryOwnerRow(table, pattern, out int patternRow);
            if (!createdHas || !patternHas) continue;
            var createdBytes = blob.Row(table, createdRow);
            var patternBytes = blob.Row(table, patternRow);
            if (!createdBytes.SequenceEqual(patternBytes))
                throw new SaveFormatException($"{displayName} kept item flags from a different kind of item, so the save was not kept.");
        }
    }

    private static void RequireStack(NewAgeBlob blob, int entity, int amount, string displayName)
    {
        if (!blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out int stackRow))
            throw new SaveFormatException($"{displayName} has no stack record, so the save was not kept.");
        if (!blob.TryOwnerRow("game.inventory.v0.StackMemberComponent", entity, out int memberRow))
            throw new SaveFormatException($"{displayName} is not marked as a stack member, so the save was not kept.");

        ulong stackAt = blob.ReadU64("game.inventory.v0.NewStackComponent", stackRow, 0);
        if (!blob.ByName.TryGetValue("game.inventory.v0.Stack", out var stackTable))
            throw new SaveFormatException($"{displayName} has no stack table, so the save was not kept.");
        int stackOffset = blob.DataOffset(stackAt);
        int stackIndex = (stackOffset - stackTable.Start) / stackTable.RowLength;
        if (stackIndex < 0 || stackIndex >= stackTable.RowCount)
            throw new SaveFormatException($"{displayName} points at a missing stack, so the save was not kept.");

        var stack = blob.Row("game.inventory.v0.Stack", stackIndex);
        ulong itemsBegin = BinaryUtil.U64(stack, 0);
        ulong itemsEnd = BinaryUtil.U64(stack, 8);
        ulong entriesBegin = BinaryUtil.U64(stack, 16);
        ulong entriesEnd = BinaryUtil.U64(stack, 24);
        if (itemsEnd != itemsBegin + 8 || entriesEnd <= entriesBegin || (entriesEnd - entriesBegin) % 8 != 0)
            throw new SaveFormatException($"{displayName} has a stack layout the game would not recognise, so the save was not kept.");

        if (!blob.ByName.TryGetValue("game.inventory.v0.StackEntry", out var entryTable))
            throw new SaveFormatException($"{displayName} has no stack entry table, so the save was not kept.");
        ulong entryStart = (ulong)(entryTable.Start - NewAgeBlob.HeaderLength);
        ulong entryStop = entryStart + (ulong)(entryTable.RowCount * entryTable.RowLength);
        if (entriesBegin < entryStart || entriesEnd > entryStop)
            throw new SaveFormatException($"{displayName} stack entries are outside the stack entry table, so the save was not kept.");

        ulong itemRef = BinaryUtil.U64(blob.ReadData(itemsBegin, 8), 0);
        string itemId = new LarianGuid(blob.ReadData(itemRef, 16).ToArray()).ToText();
        if (!itemId.Equals(blob.Entities[entity].ToText(), StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{displayName} stack does not name the new item, so the save was not kept.");

        ulong memberRef = blob.ReadU64("game.inventory.v0.StackMemberComponent", memberRow, 0);
        string memberId = new LarianGuid(blob.ReadData(memberRef, 16).ToArray()).ToText();
        if (!memberId.Equals(blob.Entities[entity].ToText(), StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{displayName} stack member does not name the new item, so the save was not kept.");

        int found = 0;
        int entries = (int)((entriesEnd - entriesBegin) / 8);
        for (int i = 0; i < entries; i++)
        {
            var entry = blob.ReadData(entriesBegin + (ulong)(i * 8), 8);
            if (BinaryUtil.U32(entry, 4) == (uint)amount) found++;
        }
        if (found == 0)
            throw new SaveFormatException($"{displayName} stack amount was not written, so the save was not kept.");

        bool saveHasId = false;
        if (blob.ByName.TryGetValue("game.inventory.v0.StackEntry", out var allEntries))
        {
            for (int row = 0; row < allEntries.RowCount; row++)
            {
                if (BinaryUtil.U32(blob.Row("game.inventory.v0.StackEntry", row), 0) != 0)
                {
                    saveHasId = true;
                    break;
                }
            }
        }
        if (saveHasId)
        {
            for (int i = 0; i < entries; i++)
            {
                var entry = blob.ReadData(entriesBegin + (ulong)(i * 8), 8);
                if (BinaryUtil.U32(entry, 4) == (uint)amount && BinaryUtil.U32(entry, 0) == 0)
                    throw new SaveFormatException($"{displayName} stack is missing the save's stack id, so the save was not kept.");
            }
        }
    }

    private static void RequireIconLength(NewAgeBlob blob, int entity, CatalogItem item)
    {
        if (!blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int visualRow))
            throw new SaveFormatException($"{item.DisplayName} has no visual record, so the save was not kept.");
        var visual = blob.Row("game.visual.v5.GameObjectVisualComponent", visualRow);
        if (visual.Length < 44)
            throw new SaveFormatException($"{item.DisplayName} has a visual record the game would not recognise, so the save was not kept.");
        uint length = BinaryUtil.U32(visual, 40);
        if (length == 0 || length > 120)
            throw new SaveFormatException($"{item.DisplayName} has an icon length the game would not recognise, so the save was not kept.");
        string text = ReadIconText(blob, BinaryUtil.U64(visual, 32), length);
        if (text.Length != (int)length || text.Contains('\0'))
            throw new SaveFormatException($"{item.DisplayName} icon length counts the trailing zero, so the save was not kept.");
        if (!string.IsNullOrWhiteSpace(item.Icon) && !text.Equals(item.Icon, StringComparison.Ordinal))
            throw new SaveFormatException($"{item.DisplayName} does not carry the chosen icon, so the save was not kept.");

        if (blob.TryOwnerRow("game.icons.v2.Component", entity, out int iconRow))
        {
            var icon = blob.Row("game.icons.v2.Component", iconRow);
            if (icon.Length >= 16)
            {
                ulong begin = BinaryUtil.U64(icon, 0);
                ulong end = BinaryUtil.U64(icon, 8);
                if (end >= begin + 12 && end - begin <= 200)
                {
                    var record = blob.ReadData(begin, (int)(end - begin));
                    uint iconLength = BinaryUtil.U32(record, 8);
                    if (iconLength != length)
                        throw new SaveFormatException($"{item.DisplayName} icon length does not match its visual record, so the save was not kept.");
                }
            }
        }
    }

    private static string ReadIconText(NewAgeBlob blob, ulong at, uint length)
    {
        try { return System.Text.Encoding.ASCII.GetString(blob.ReadData(at, (int)length)); }
        catch { return ""; }
    }

    private static void RequireSameStatsFactory(LsfDocument globals, string newEntityId, CatalogItem item)
    {
        var created = FindFactory(globals, newEntityId);
        if (created == null) return;
        string createdSpell = Variable(created.Value.Item, "ProjectileSpell");

        bool sawSameStats = false;
        foreach (var other in ItemAdder.ReadFactoryItems(globals))
        {
            if (other.EntityId.Equals(newEntityId, StringComparison.OrdinalIgnoreCase)) continue;
            if (!ItemAdder.IsReferenceItem(other.EntityId)) continue;
            if (!other.Stats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase)) continue;
            var pattern = FindFactory(globals, other.EntityId);
            if (pattern == null) continue;
            sawSameStats = true;
            var createdKids = created.Value.Item.Children.Select(child => child.Name).ToList();
            var patternKids = pattern.Value.Item.Children.Select(child => child.Name).ToList();
            if (!createdKids.SequenceEqual(patternKids, StringComparer.Ordinal) || VariableCount(created.Value.Item) != VariableCount(pattern.Value.Item))
                continue;
            string patternSpell = Variable(pattern.Value.Item, "ProjectileSpell");
            if (patternSpell.Length > 0 && (createdSpell.Length == 0 || !patternSpell.Equals(createdSpell, StringComparison.Ordinal)))
                continue;
            return;
        }
        if (sawSameStats)
            throw new SaveFormatException($"{item.DisplayName} does not have the same factory record as a real item with those stats, so the save was not kept.");
    }

    private static string Variable(LsfNode item, string key)
    {
        foreach (var node in Walk(item))
        {
            if (node.Name != "VariablesVariant") continue;
            string found = AttributeText(node, "Key");
            if (!found.Equals(key, StringComparison.Ordinal)) continue;
            return AttributeText(node, "Value");
        }
        return "";
    }

    private static string AttributeText(LsfNode node, string name)
    {
        var attr = node.Attributes.FirstOrDefault(a => a.Name == name);
        if (attr == null || attr.Value.Length == 0) return "";
        return Encoding.UTF8.GetString(attr.Value).TrimEnd('\0');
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

    private static string StatsOf(LsfDocument globals, string entityId)
    {
        var found = FindFactory(globals, entityId);
        return found == null ? "" : (globals.ReadString(found.Value.Item, "Stats") ?? "").TrimEnd('\0');
    }

    private static string ReadIcon(NewAgeBlob blob, int entity)
    {
        if (!blob.TryOwnerRow("game.icons.v2.Component", entity, out int row)) return "";
        var data = blob.Row("game.icons.v2.Component", row);
        if (data.Length < 16) return "";
        ulong begin = BinaryUtil.U64(data, 0);
        ulong end = BinaryUtil.U64(data, 8);
        if (end < begin + 12 || end - begin > 200) return "";
        var record = blob.ReadData(begin, (int)(end - begin));
        uint length = BinaryUtil.U32(record, 8);
        if (length == 0 || length > 120) return "";
        try { return BinaryUtil.ReadCString(blob.ReadData(BinaryUtil.U64(record, 0), (int)length)); }
        catch { return ""; }
    }

    private static void RequireIdentifierRow(NewAgeBlob blob, string entityId, string displayName)
    {
        var guid = LarianGuid.Parse(entityId);
        if (blob.FindReference(guid) == null)
            throw new SaveFormatException($"{displayName} is missing from the save's identifier table, so the save was not kept.");
    }

    private static void RequireTemplate(NewAgeBlob blob, int entity, string table, string template, string displayName)
    {
        if (!blob.TryOwnerRow(table, entity, out int row))
            throw new SaveFormatException($"{displayName} is missing {table}, so the save was not kept.");
        var data = blob.Row(table, row);
        if (data.Length < 12 || BinaryUtil.U32(data, 8) != 36)
            throw new SaveFormatException($"{displayName} has a template record the game would not recognise, so the save was not kept.");
        string text = Encoding.ASCII.GetString(blob.ReadData(BinaryUtil.U64(data, 0), 36)).TrimEnd('\0');
        if (!text.Equals(Normalize(template), StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{displayName} does not carry the chosen template, so the save was not kept.");
    }

    private static void RequireFactory(LsfDocument globals, string newEntityId, string patternEntityId, CatalogItem item)
    {
        var created = FindFactory(globals, newEntityId)
            ?? throw new SaveFormatException($"{item.DisplayName} is missing from the item factory, so the save was not kept.");
        var pattern = FindFactory(globals, patternEntityId)
            ?? throw new SaveFormatException($"{item.DisplayName} has no factory record to compare against, so the save was not kept.");

        string stats = (globals.ReadString(created.Item, "Stats") ?? "").TrimEnd('\0');
        if (!stats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{item.DisplayName} does not carry the chosen stats name, so the save was not kept.");

        var templateAttr = globals.FindAttribute(created.Item, "CurrentTemplate");
        string template = templateAttr is { Value.Length: 16 } ? new LarianGuid(templateAttr.Value).ToText() : "";
        if (!template.Equals(Normalize(item.Template), StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{item.DisplayName} does not carry the chosen template in the item factory, so the save was not kept.");

        var createdKids = created.Item.Children.Select(c => c.Name).ToList();
        var patternKids = pattern.Item.Children.Select(c => c.Name).ToList();
        if (!createdKids.SequenceEqual(patternKids, StringComparer.Ordinal))
            throw new SaveFormatException($"{item.DisplayName} does not have the same factory sections as a real item of the same kind, so the save was not kept.");

        if (VariableCount(created.Item) != VariableCount(pattern.Item))
            throw new SaveFormatException($"{item.DisplayName} kept script variables from a different kind of item, so the save was not kept.");

        string patternStats = (globals.ReadString(pattern.Item, "Stats") ?? "").TrimEnd('\0');
        if (!patternStats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase) && ContainsText(created.Item, patternStats))
            throw new SaveFormatException($"{item.DisplayName} still names the item it was copied from, so the save was not kept.");

        string patternUuid = CreatorUuid(pattern.Creator);
        string createdUuid = CreatorUuid(created.Creator);
        if (patternUuid.Length > 0 && !patternUuid.Equals(createdUuid, StringComparison.OrdinalIgnoreCase) && ContainsText(created.Item, patternUuid))
            throw new SaveFormatException($"{item.DisplayName} still points at the item it was copied from, so the save was not kept.");
    }

    private static void RequireInventory(NewAgeBlob blob, int entity, string displayName)
    {
        if (!blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out int row))
            throw new SaveFormatException($"{displayName} is not in an inventory, so the save was not kept.");
        ulong memberAt = blob.ReadU64("game.inventory.v0.MemberComponent", row, 0);
        var member = blob.ReadData(memberAt, 16);
        var inventoryId = new LarianGuid(blob.ReadData(BinaryUtil.U64(member, 0), 16).ToArray()).ToText();
        if (!blob.EntityIndex.TryGetValue(inventoryId, out int inventory))
            throw new SaveFormatException($"{displayName} points at a missing pack, so the save was not kept.");
        if (!blob.TryOwnerRow("game.inventory.v1.ContainerComponent", inventory, out int containerRow))
            throw new SaveFormatException($"{displayName}'s pack has no item list, so the save was not kept.");

        var container = blob.Row("game.inventory.v1.ContainerComponent", containerRow);
        ulong valuesBegin = BinaryUtil.U64(container, 16);
        ulong valuesEnd = BinaryUtil.U64(container, 24);
        if (valuesEnd <= valuesBegin || (valuesEnd - valuesBegin) % 8 != 0)
            throw new SaveFormatException($"{displayName} is not listed in its pack, so the save was not kept.");
        int count = (int)((valuesEnd - valuesBegin) / 8);
        var values = blob.ReadData(valuesBegin, count * 8);
        string wanted = blob.Entities[entity].ToText();
        for (int i = count - 1; i >= 0; i--)
        {
            var slot = blob.ReadData(BinaryUtil.U64(values, i * 8), 16);
            string found = new LarianGuid(blob.ReadData(BinaryUtil.U64(slot, 0), 16).ToArray()).ToText();
            if (found.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                RequireContainerData(blob, inventory, displayName);
                return;
            }
        }
        throw new SaveFormatException($"{displayName} is not listed in its pack, so the save was not kept.");
    }

    internal static void RequireContainerData(NewAgeBlob blob, int inventory, string displayName)
    {
        if (!blob.TryOwnerRow("game.inventory.v1.ContainerDataComponent", inventory, out int dataRow)) return;
        var data = blob.Row("game.inventory.v1.ContainerDataComponent", dataRow);
        if (data.Length < 8) return;
        if (!blob.TryOwnerRow("game.inventory.v1.ContainerComponent", inventory, out int containerRow)) return;
        var container = blob.Row("game.inventory.v1.ContainerComponent", containerRow);
        ulong keysBegin = BinaryUtil.U64(container, 0);
        ulong keysEnd = BinaryUtil.U64(container, 8);
        ulong valuesBegin = BinaryUtil.U64(container, 16);
        ulong valuesEnd = BinaryUtil.U64(container, 24);
        var used = new HashSet<int>();
        if (keysBegin != ulong.MaxValue && keysEnd > keysBegin)
        {
            int count = (int)((keysEnd - keysBegin) / 2);
            var keys = blob.ReadData(keysBegin, count * 2);
            for (int i = 0; i < count; i++)
                used.Add(BinaryUtil.U16(keys, i * 2));
        }
        int unused = 0;
        while (used.Contains(unused)) unused++;
        uint next = 0;
        if (valuesBegin != ulong.MaxValue && valuesEnd > valuesBegin)
        {
            int count = (int)((valuesEnd - valuesBegin) / 8);
            var values = blob.ReadData(valuesBegin, count * 8);
            for (int i = 0; i < count; i++)
            {
                var record = blob.ReadData(BinaryUtil.U64(values, i * 8), 16);
                next = Math.Max(next, BinaryUtil.U32(record, 8) + 1);
            }
        }
        if (BinaryUtil.U16(data, 0) != unused || BinaryUtil.U32(data, 4) != next)
            throw new SaveFormatException($"{displayName}'s pack counters were not updated, so the save was not kept.");
    }

    private static HashSet<string> Components(NewAgeBlob blob, int entity)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var table in blob.Tables)
        {
            if (table.Owners != null && blob.TryOwnerRow(table.Name, entity, out _))
                names.Add(table.Name);
        }
        return names;
    }

    private static (LsfNode Creator, LsfNode Item)? FindFactory(LsfDocument globals, string entityId) =>
        globals.FindFactoryItem(entityId);

    private static int VariableCount(LsfNode item)
    {
        var manager = item.Children.FirstOrDefault(c => c.Name == "VariableManager");
        if (manager == null) return 0;
        return CountNamed(manager, "VariablesVariant");
    }

    private static int CountNamed(LsfNode node, string name)
    {
        int count = node.Name == name ? 1 : 0;
        foreach (var child in node.Children)
            count += CountNamed(child, name);
        return count;
    }

    private static bool ContainsText(LsfNode node, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var attr in node.Attributes)
        {
            if (attr.Value.Length == 0 || attr.Value.Length > 200) continue;
            if (attr.Value.All(b => b == 0 || (b >= 32 && b < 127))
                && Encoding.UTF8.GetString(attr.Value).TrimEnd('\0').Equals(text, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        foreach (var child in node.Children)
            if (ContainsText(child, text)) return true;
        return false;
    }

    private static string CreatorUuid(LsfNode creator)
    {
        var attr = creator.Attributes.FirstOrDefault(a => a.Name == "UUID");
        if (attr == null || attr.Value.Length != 16) return "";
        return new LarianGuid(attr.Value).ToText();
    }

    private static string Normalize(string template) =>
        Guid.TryParse(template, out var guid) ? guid.ToString() : template;

    private static string Join(IEnumerable<string> names)
    {
        string text = string.Join(", ", names);
        return text.Length == 0 ? "none" : text;
    }
}
