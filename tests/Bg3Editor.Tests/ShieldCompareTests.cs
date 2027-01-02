using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class ShieldCompareTests
{
    private const string FreshOriginal = "/tmp/shield-compare/fresh/fresh-original.lsv";
    private const string FreshSe = "/tmp/shield-compare/fresh/fresh-se-shield.lsv";
    private const string FreshHang = "/tmp/shield-compare/fresh/fresh-v19-shield.lsv";
    private const string FreshV20Hang = "/tmp/shield-compare/v20hang/fresh-v20-shield-hang.lsv";
    private const string BlightedOriginal = "/tmp/b821/original/b821-original.lsv";
    private const string BlightedSe = "/tmp/shield-compare/b822/b822-se-shield.lsv";
    private const string BlightedHang = "/tmp/shield-compare/e7/b821-e7-shield-hang.lsv";

    [Fact, Trait("Category", "Core")]
    public void The_fresh_v19_shield_save_is_refused_for_a_missing_icon_table_row()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(FreshHang)) return;
        var error = Assert.Throws<SaveFormatException>(() => SaveIntegrity.VerifyFiles(FreshOriginal, FreshHang));
        Assert.Contains("so the save was not kept", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact, Trait("Category", "Core")]
    public void The_fresh_v20_shield_save_is_refused_for_an_unpacked_icon_record()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(FreshV20Hang)) return;
        var error = Assert.Throws<SaveFormatException>(() =>
        {
            var package = LspkPackage.Read(FreshV20Hang);
            var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
            NewAgeBlob.FromGlobals(globals).VerifyGameLayout();
        });
        Assert.Contains("icon table", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact, Trait("Category", "Core")]
    public void The_blighted_e7_shield_save_is_refused_for_a_missing_icon_table_row()
    {
        if (!File.Exists(BlightedOriginal) || !File.Exists(BlightedHang)) return;
        var error = Assert.Throws<SaveFormatException>(() => SaveIntegrity.VerifyFiles(BlightedOriginal, BlightedHang));
        Assert.Contains("so the save was not kept", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact, Trait("Category", "Core")]
    public void Fresh_script_extender_shield_keeps_its_icon_in_the_icon_table()
    {
        if (!File.Exists(FreshSe)) return;
        AssertShieldIconRegistered(FreshSe);
    }

    [Fact, Trait("Category", "Core")]
    public void Blighted_script_extender_shield_keeps_its_icon_in_the_icon_table()
    {
        if (!File.Exists(BlightedSe)) return;
        AssertShieldIconRegistered(BlightedSe);
    }

    [Fact, Trait("Category", "Core")]
    public void Fresh_synthesized_shield_matches_the_script_extender_spawn()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(FreshSe)) return;
        AssertSynthesizedShieldMatches(FreshOriginal, FreshSe, "Party member");
    }

    [Fact, Trait("Category", "Core")]
    public void Blighted_synthesized_shield_matches_the_script_extender_spawn()
    {
        if (!File.Exists(BlightedOriginal) || !File.Exists(BlightedSe)) return;
        AssertSynthesizedShieldMatches(BlightedOriginal, BlightedSe, "Tav Test");
    }

    private static void AssertShieldIconRegistered(string path)
    {
        var (globals, blob) = Read(path);
        var shield = ItemAdder.ReadFactoryItems(globals).Single(item => item.Stats == "ARM_Shield_D");
        Assert.True(blob.EntityIndex.TryGetValue(shield.EntityId, out int entity));
        ItemStructureCheck.RequireIconTable(blob, entity, "Shield D");
    }

    private static void AssertSynthesizedShieldMatches(string source, string reference, string characterName)
    {
        var se = Read(reference);
        var seShield = ItemAdder.ReadFactoryItems(se.Globals).Single(item => item.Stats == "ARM_Shield_D");
        Assert.True(se.Blob.EntityIndex.TryGetValue(seShield.EntityId, out int seEntity));
        var seIdentity = ReadIdentity(se.Blob, seEntity);
        var seFactory = FactoryItem(se.Globals, seShield.EntityId);
        ItemStructureCheck.RequireIconTable(se.Blob, seEntity, "Shield D");

        var package = LspkPackage.Read(source);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var snapshot = SaveIntegrity.Capture(blob);
        var loaded = new SaveService().Load(source);
        var hero = loaded.Characters.FirstOrDefault(character => character.DisplayName == characterName)
            ?? loaded.Characters.First(character => character.InParty);

        ItemLibrary.ForceLibrary = true;
        string added;
        try
        {
            added = ItemAdder.Add(globals, blob, hero.EntityId, Shield(seIdentity.Template, seIdentity.Icon), 1);
        }
        finally
        {
            ItemLibrary.ForceLibrary = false;
        }

        blob.PackToGameLayout();
        blob = new NewAgeBlob(blob.Bytes);
        InventoryGuard.Validate(blob);
        SaveIntegrity.Verify(snapshot, globals, blob, null);

        Assert.True(blob.EntityIndex.TryGetValue(added, out int entity));
        ItemStructureCheck.RequirePooledIdentity(blob, entity, Shield(seIdentity.Template, seIdentity.Icon));
        ItemStructureCheck.RequireIconTable(blob, entity, "Shield D");

        var identity = ReadIdentity(blob, entity);
        Assert.Equal(seIdentity.Template, identity.Template, ignoreCase: true);
        Assert.Equal(seIdentity.Icon, identity.Icon);
        Assert.Equal(identity.TemplateAt, identity.VisualTemplateAt);
        Assert.Equal(identity.IconAt, identity.VisualIconAt);

        var factory = FactoryItem(globals, added);
        Assert.Equal(seShield.Stats, ItemAdder.ReadFactoryItems(globals).Single(item => item.EntityId == added).Stats);
        Assert.Equal(seShield.Template, ItemAdder.ReadFactoryItems(globals).Single(item => item.EntityId == added).Template, ignoreCase: true);
        Assert.Equal(FactoryFlags(se.Globals, seFactory), FactoryFlags(globals, factory));
        Assert.Null(globals.FindAttribute(factory, "UnsoldGenerated"));
        Assert.Null(se.Globals.FindAttribute(seFactory, "UnsoldGenerated"));

        var seComponents = Components(se.Blob, seEntity);
        var writtenComponents = Components(blob, entity);
        foreach (var name in seComponents)
        {
            if (name is "game.inventory.v0.WieldingComponent" or "game.inventory.v0.WieldedComponent") continue;
            Assert.Contains(name, writtenComponents);
        }
        var extra = writtenComponents.Except(seComponents).Where(name => name is not ("game.inventory.v0.WieldingComponent" or "game.inventory.v0.WieldedComponent")).ToList();
        Assert.Empty(extra);
        Assert.DoesNotContain("game.v0.InventoryItemDataPopulatedComponent", writtenComponents);
        AssertPackedRecords(blob, "game.icons.v2.Component");
        AssertPackedRecords(blob, "game.display_names.v2.Component");
        Assert.Equal(1, DisplayUsers(blob, entity));
        AssertRecordInTable(blob, "game.icons.v2.Component", entity, "game.icons.v1.Icon");
        AssertRecordInTable(blob, "game.display_names.v2.Component", entity, "game.display_names.v0.DisplayNameTS");
        AssertExistingPointersHold(Read(source).Blob, blob);
        AssertKnownPointersResolve(blob);
        AssertExistingOwnerListsHold(Read(source).Blob, blob);
        Assert.Empty(NewAgeAudit.Validate(blob));

        var root = globals.FindRoot("NewAge")!;
        var attr = globals.FindAttribute(root, "NewAge")!;
        blob.RefreshChecksum();
        globals.ReplaceScratchBuffer(attr, blob.Bytes);
        package.Replace("Globals.lsf", globals.Write());
        byte[] written = package.Write();
        var check = LspkPackage.Read(written);
        var writtenGlobals = LsfDocument.Read(check.Require("Globals.lsf").Uncompressed);
        var writtenBlob = NewAgeBlob.FromGlobals(writtenGlobals);
        var writtenShield = ItemAdder.ReadFactoryItems(writtenGlobals).Single(item => item.EntityId == added);
        Assert.Equal("ARM_Shield_D", writtenShield.Stats);
        Assert.True(writtenBlob.EntityIndex.TryGetValue(added, out int writtenEntity));
        ItemStructureCheck.RequireIconTable(writtenBlob, writtenEntity, "Shield D");
        SaveIntegrity.VerifyFiles(source, WriteTemp(written));
    }

    private static string WriteTemp(byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), "bg3-shield-" + Guid.NewGuid().ToString("N") + ".lsv");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) Read(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }

    private static CatalogItem Shield(string template, string icon) => new()
    {
        Stats = "ARM_Shield_D",
        Template = template,
        DisplayName = "Shield D",
        Icon = icon,
        Slot = "Melee Offhand Weapon",
        StatsType = "Armor",
        ProficiencyGroup = "Shields",
        Shield = "Yes",
        ArmorType = "None",
        Stackable = false,
        FromGame = true
    };

    private static (string Template, string Icon, ulong TemplateAt, ulong VisualTemplateAt, ulong IconAt, ulong VisualIconAt) ReadIdentity(NewAgeBlob blob, int entity)
    {
        ulong templateAt = 0, visualTemplateAt = 0, iconAt = 0, visualIconAt = 0;
        string template = "", icon = "";
        if (blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out int templateRow))
        {
            var row = blob.Row("game.templates.v0.TemplateComponent", templateRow);
            templateAt = BinaryUtil.U64(row, 0);
            template = System.Text.Encoding.ASCII.GetString(blob.ReadData(templateAt, 36));
        }
        if (blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int visualRow))
        {
            var row = blob.Row("game.visual.v5.GameObjectVisualComponent", visualRow);
            visualTemplateAt = BinaryUtil.U64(row, 0);
            visualIconAt = BinaryUtil.U64(row, 32);
            uint length = BinaryUtil.U32(row, 40);
            icon = System.Text.Encoding.ASCII.GetString(blob.ReadData(visualIconAt, (int)length));
        }
        if (blob.TryOwnerRow("game.icons.v2.Component", entity, out int iconRow))
        {
            var row = blob.Row("game.icons.v2.Component", iconRow);
            var record = blob.ReadData(BinaryUtil.U64(row, 0), (int)(BinaryUtil.U64(row, 8) - BinaryUtil.U64(row, 0)));
            iconAt = BinaryUtil.U64(record, 0);
        }
        return (template, icon, templateAt, visualTemplateAt, iconAt, visualIconAt);
    }

    private static LsfNode FactoryItem(LsfDocument globals, string entityId)
    {
        var factory = globals.Nodes.First(n => n.Name == "ItemFactory");
        var creators = factory.Children.First(c => c.Name == "Creators").Children.Where(c => c.Name == "Creator").ToList();
        var items = factory.Children.First(c => c.Name == "Items").Children.Where(c => c.Name == "Item").ToList();
        for (int i = 0; i < Math.Min(creators.Count, items.Count); i++)
        {
            var entity = globals.FindAttribute(creators[i], "Entity");
            if (entity is not { Value.Length: 16 }) continue;
            if (new LarianGuid(entity.Value).ToText().Equals(entityId, StringComparison.OrdinalIgnoreCase))
                return items[i];
        }
        throw new InvalidOperationException("Shield factory record is missing.");
    }

    private static byte[] FactoryFlags(LsfDocument globals, LsfNode item)
    {
        var flags = globals.FindAttribute(item, "Flags");
        Assert.NotNull(flags);
        return flags!.Value;
    }

    private static void AssertRecordInTable(NewAgeBlob blob, string component, int entity, string tableName)
    {
        int row = blob.OwnerRow(component, entity);
        ulong begin = blob.ReadU64(component, row, 0);
        ulong end = blob.ReadU64(component, row, 8);
        var table = blob.Require(tableName);
        ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
        ulong stop = start + (ulong)(table.RowCount * table.RowLength);
        Assert.True(begin >= start && end <= stop && end > begin);
        Assert.Equal(0UL, (begin - start) % (ulong)table.RowLength);
    }

    private static void AssertKnownPointersResolve(NewAgeBlob blob)
    {
        foreach (var tableName in new[] { "game.templates.v0.TemplateComponent", "game.visual.v5.GameObjectVisualComponent" })
        {
            var table = blob.Require(tableName);
            for (int row = 0; row < table.RowCount; row++)
            {
                ulong at = blob.ReadU64(tableName, row, 0);
                Assert.True(at + 36 <= blob.DataSize);
                string text = System.Text.Encoding.ASCII.GetString(blob.ReadData(at, 36));
                Assert.True(Guid.TryParse(text, out _));
            }
        }

        var icons = blob.Require("game.icons.v2.Component");
        var iconTable = blob.Require("game.icons.v1.Icon");
        ulong iconStart = (ulong)(iconTable.Start - NewAgeBlob.HeaderLength);
        ulong iconEnd = iconStart + (ulong)(iconTable.RowCount * iconTable.RowLength);
        for (int row = 0; row < icons.RowCount; row++)
        {
            ulong begin = blob.ReadU64(icons.Name, row, 0);
            ulong end = blob.ReadU64(icons.Name, row, 8);
            Assert.True(begin >= iconStart && end <= iconEnd);
            var record = blob.ReadData(begin, 24);
            ulong textAt = BinaryUtil.U64(record, 0);
            uint length = BinaryUtil.U32(record, 8);
            Assert.True(length > 0 && textAt + length <= blob.DataSize);
        }

        var names = blob.Require("game.display_names.v2.Component");
        var nameTable = blob.Require("game.display_names.v0.DisplayNameTS");
        var translated = blob.Require("core.v0.TranslatedString");
        ulong nameStart = (ulong)(nameTable.Start - NewAgeBlob.HeaderLength);
        ulong nameEnd = nameStart + (ulong)(nameTable.RowCount * nameTable.RowLength);
        ulong textStart = (ulong)(translated.Start - NewAgeBlob.HeaderLength);
        ulong textEnd = textStart + (ulong)(translated.RowCount * translated.RowLength);
        for (int row = 0; row < names.RowCount; row++)
        {
            ulong begin = blob.ReadU64(names.Name, row, 0);
            ulong end = blob.ReadU64(names.Name, row, 8);
            Assert.True(begin >= nameStart && end <= nameEnd && end > begin);
            var record = blob.ReadData(begin, (int)(end - begin));
            for (int off = 0; off + 32 <= record.Length; off += 32)
            {
                ulong handle = BinaryUtil.U64(record, off);
                if (handle == ulong.MaxValue) continue;
                Assert.True(handle >= textStart && handle + 8 <= textEnd);
                ulong target = BinaryUtil.U64(blob.ReadData(handle, 8), 0);
                Assert.True(target < blob.DataSize);
            }
        }
    }

    private static void AssertPackedRecords(NewAgeBlob blob, string table)
    {
        var spans = new List<(ulong Begin, ulong End)>();
        var info = blob.Require(table);
        for (int row = 0; row < info.RowCount; row++)
            spans.Add((blob.ReadU64(table, row, 0), blob.ReadU64(table, row, 8)));
        var unique = spans.Distinct().OrderBy(span => span.Begin).ToList();
        for (int i = 1; i < unique.Count; i++)
            Assert.Equal(unique[i - 1].End, unique[i].Begin);
    }

    private static int DisplayUsers(NewAgeBlob blob, int entity)
    {
        int row = blob.OwnerRow("game.display_names.v2.Component", entity);
        ulong begin = blob.ReadU64("game.display_names.v2.Component", row, 0);
        var table = blob.Require("game.display_names.v2.Component");
        int users = 0;
        for (int i = 0; i < table.RowCount; i++)
        {
            if (blob.ReadU64(table.Name, i, 0) == begin) users++;
        }
        return users;
    }

    private static void AssertExistingPointersHold(NewAgeBlob before, NewAgeBlob after)
    {
        foreach (var tableName in new[] { "game.templates.v0.TemplateComponent", "game.visual.v5.GameObjectVisualComponent" })
        {
            var table = before.Require(tableName);
            for (int row = 0; row < table.RowCount; row++)
            {
                string id = before.Entities[table.Owners![row]].ToText();
                Assert.True(after.EntityIndex.TryGetValue(id, out int entity));
                int other = after.OwnerRow(tableName, entity);
                var oldRow = before.Row(tableName, row);
                var newRow = after.Row(tableName, other);
                ulong oldAt = BinaryUtil.U64(oldRow, 0);
                ulong newAt = BinaryUtil.U64(newRow, 0);
                Assert.Equal(before.ReadData(oldAt, 36).ToArray(), after.ReadData(newAt, 36).ToArray());
            }
        }

        var icons = before.Require("game.icons.v2.Component");
        for (int row = 0; row < icons.RowCount; row++)
        {
            string id = before.Entities[icons.Owners![row]].ToText();
            int entity = after.EntityIndex[id];
            int other = after.OwnerRow(icons.Name, entity);
            string oldIcon = IconText(before, before.Row(icons.Name, row));
            string newIcon = IconText(after, after.Row(icons.Name, other));
            Assert.Equal(oldIcon, newIcon);
        }

        var names = before.Require("game.display_names.v2.Component");
        for (int row = 0; row < names.RowCount; row++)
        {
            string id = before.Entities[names.Owners![row]].ToText();
            int entity = after.EntityIndex[id];
            int other = after.OwnerRow(names.Name, entity);
            Assert.Equal(DisplayTargets(before, before.Row(names.Name, row)), DisplayTargets(after, after.Row(names.Name, other)));
        }
    }

    private static string IconText(NewAgeBlob blob, ReadOnlySpan<byte> row)
    {
        ulong begin = BinaryUtil.U64(row, 0);
        ulong end = BinaryUtil.U64(row, 8);
        var record = blob.ReadData(begin, (int)(end - begin));
        uint length = BinaryUtil.U32(record, 8);
        return System.Text.Encoding.ASCII.GetString(blob.ReadData(BinaryUtil.U64(record, 0), (int)length));
    }

    private static string DisplayTargets(NewAgeBlob blob, ReadOnlySpan<byte> component)
    {
        ulong begin = BinaryUtil.U64(component, 0);
        ulong end = BinaryUtil.U64(component, 8);
        var record = blob.ReadData(begin, (int)(end - begin));
        var parts = new List<string>();
        for (int off = 0; off + 32 <= record.Length; off += 32)
        {
            ulong ptr = BinaryUtil.U64(record, off);
            if (ptr == ulong.MaxValue || ptr + 8 > blob.DataSize) 
            {
                parts.Add("");
                continue;
            }
            // The handle names a translated-string row. That row starts with the
            // offset of the text. The stored length is not always the pointer width.
            ulong handle = BinaryUtil.U64(blob.ReadData(ptr, 8), 0);
            if (handle + 16 > blob.DataSize)
            {
                parts.Add(handle.ToString("X"));
                continue;
            }
            parts.Add(System.Text.Encoding.ASCII.GetString(blob.ReadData(handle, 16).ToArray()));
        }
        return string.Join("|", parts);
    }

    private static void AssertExistingOwnerListsHold(NewAgeBlob before, NewAgeBlob after)
    {
        var oldLists = before.OwnerListKeys();
        var newLists = after.OwnerListKeys();
        foreach (var pair in oldLists)
        {
            Assert.True(newLists.TryGetValue(pair.Key, out string? now), pair.Key);
            Assert.Equal(pair.Value, now);
        }
    }

    private static HashSet<string> Components(NewAgeBlob blob, int entity)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var table in blob.Tables)
        {
            if (table.Owners == null) continue;
            if (Array.IndexOf(table.Owners, entity) >= 0)
                names.Add(table.Name);
        }
        return names;
    }
}
