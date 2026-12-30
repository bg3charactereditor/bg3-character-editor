using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.2.0 root fix: while items are added the working block grows past the size the save had, and
/// leftover table copies sit in the new range. Plain numbers in table rows that landed on a row of
/// such a copy were treated as pointers and silently rewritten (v1.0.3 and early v1.2.0 builds):
/// game.shapeshift.v6.State +504, the game.shapeshift.v0.E* enum tables and game.hotbar.v2.Slot +40.
/// These tests use real saves kept outside the repository.
/// </summary>
public class V120RootFixTests
{
    private const string Wyll117 = "/tmp/bg3-test-saves/wyll-wild117/wyll-wild117.lsv";
    private const string LastLight = "/tmp/bg3-test-saves/bard-lastlight-late/bard-lastlight-late.lsv";
    private const string TavBv = "/tmp/bg3-test-saves/tav-bv821/tav-bv821.lsv";
    private const string Rosymorn = "/tmp/bg3-test-saves/rosymorn/rosymorn.lsv";

    private static readonly string[] Many =
    {
        "OBJ_Potion_Healing:5", "WPN_Longsword_1:1", "ARM_Shield_D:1", "OBJ_ArrowOfBeastSlaying:10",
        "MAG_MeleeDebuff_AttackDebuff12versatile_OnDamage_Longsword:1", "OBJ_Keychain:1",
        "OBJ_Kit_ThievesTools:3", "SCR_Fireball:2",
    };

    private static CharacterEdit Items(LoadedSave loaded, string who, params string[] items)
    {
        var m = loaded.Characters.First(c => c.DisplayName.Equals(who, StringComparison.OrdinalIgnoreCase));
        var edit = new CharacterEdit { EntityId = m.EntityId, AddedItems = new List<ItemAddition>() };
        foreach (var it in items)
        {
            var p = it.Split(':');
            edit.AddedItems.Add(new ItemAddition { Stats = p[0], DisplayName = p[0], Amount = int.Parse(p[1]) });
        }
        return edit;
    }

    private static string Export(string source, string name, Func<LoadedSave, IEnumerable<CharacterEdit>> edits)
    {
        Assert.True(File.Exists(source), "missing " + source);
        string before = EquipFixtures.Sha(source);
        var loaded = new SaveService().Load(source);
        var request = new SaveEditRequest { NewSaveName = name };
        request.Characters.AddRange(edits(loaded));
        var result = new SaveService().Export(source, request, EquipFixtures.Temp("backup"), EquipFixtures.Temp("story"));
        Assert.True(result.ItemsAdded > 0);
        Assert.Equal(before, EquipFixtures.Sha(source));
        return Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
    }

    private static NewAgeBlob Blob(string lsv) => new SaveService().Load(lsv).CharacterData!;

    /// <summary>The proven non-pointer fields of every shapeshift State row keep their bytes.</summary>
    private static void AssertStateFieldsKept(NewAgeBlob a, NewAgeBlob b)
    {
        const string name = "game.shapeshift.v6.State";
        var t = a.Require(name);
        Assert.Equal(t.RowCount, b.Require(name).RowCount);
        for (int row = 0; row < t.RowCount; row++)
            foreach (int off in NewAgeBlob.StatePlainOffsets)
                Assert.True(Bytes(a, name, row, off, 8) == Bytes(b, name, row, off, 8), $"State row {row} +{off} changed");
    }

    /// <summary>The recipe flag field (+16, 8 bytes) of every recipe keeps its bytes.</summary>
    private static void AssertRecipeFlagsKept(NewAgeBlob a, NewAgeBlob b)
    {
        const string name = "game.party.v0.RecipeData";
        var t = a.Require(name);
        Assert.Equal(t.RowCount, b.Require(name).RowCount);
        for (int row = 0; row < t.RowCount; row++)
            Assert.True(Bytes(a, name, row, 16, 8) == Bytes(b, name, row, 16, 8), $"recipe row {row} +16 changed");
    }

    /// <summary>Every visual record (pointer +32, byte length +40) still names the same bytes.</summary>
    private static int AssertVisualRecordsKept(NewAgeBlob a, NewAgeBlob b)
    {
        const string name = "game.visual.v5.GameObjectVisualComponent";
        var t = a.Require(name);
        int seen = 0;
        for (int row = 0; row < t.RowCount; row++)
        {
            ulong pa = a.ReadU64(name, row, 32); uint la = a.ReadU32(name, row, 40);
            if (la == 0 || la > 4096 || pa == ulong.MaxValue || pa > a.DataSize || la > a.DataSize - pa) continue;
            ulong pb = b.ReadU64(name, row, 32); uint lb = b.ReadU32(name, row, 40);
            Assert.Equal(la, lb);
            Assert.True(pb <= b.DataSize && lb <= b.DataSize - pb, $"visual row {row} record left the data ({pb})");
            Assert.True(Convert.ToHexString(a.ReadData(pa, (int)la)) == Convert.ToHexString(b.ReadData(pb, (int)lb)), $"visual row {row} record changed");
            seen++;
        }
        return seen;
    }

    /// <summary>Every custom portrait image keeps every byte (and the 8 bytes after it).</summary>
    private static int AssertPortraitsKept(NewAgeBlob a, NewAgeBlob b)
    {
        static List<(ulong Begin, ulong End)> Portraits(NewAgeBlob x)
        {
            const string icon = "game.icon.v0.CharacterCreationCustomIconComponent";
            var list = new List<(ulong Begin, ulong End)>();
            var t = x.Require(icon);
            for (int row = 0; row < t.RowCount; row++)
            {
                ulong begin = x.ReadU64(icon, row, 0), end = x.ReadU64(icon, row, 8);
                if (begin != ulong.MaxValue && end > begin && end <= x.DataSize) list.Add((begin, end));
            }
            return list;
        }
        var ra = Portraits(a);
        var rb = Portraits(b);
        Assert.Equal(ra.Count, rb.Count);
        for (int i = 0; i < ra.Count; i++)
        {
            int len = (int)(ra[i].End - ra[i].Begin);
            Assert.Equal(len, (int)(rb[i].End - rb[i].Begin));
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(a.ReadData(ra[i].Begin, 4)));
            Assert.True(Convert.ToHexString(a.ReadData(ra[i].Begin, len)) == Convert.ToHexString(b.ReadData(rb[i].Begin, len)), $"portrait {i} bytes changed");
        }
        return ra.Count;
    }

    private static string Bytes(NewAgeBlob blob, string table, int row, int from, int length) =>
        Convert.ToHexString(blob.Row(table, row).Slice(from, length));

    /// <summary>Every row of every shapeshift enum table keeps its bytes.</summary>
    private static void AssertEnumTablesKept(NewAgeBlob a, NewAgeBlob b)
    {
        int tables = 0;
        foreach (var t in a.Tables.Where(t => t.Name.StartsWith("game.shapeshift.v0.E", StringComparison.Ordinal)))
        {
            var u = b.Require(t.Name);
            Assert.Equal(t.RowCount, u.RowCount);
            for (int row = 0; row < t.RowCount; row++)
                Assert.True(Bytes(a, t.Name, row, 0, t.RowLength) == Bytes(b, t.Name, row, 0, t.RowLength), $"{t.Name} row {row} changed");
            tables++;
        }
        Assert.True(tables > 0);
    }

    /// <summary>The flag field at +40 of every hotbar slot keeps all 8 bytes.</summary>
    private static void AssertHotbarFlagsKept(NewAgeBlob a, NewAgeBlob b)
    {
        const string name = "game.hotbar.v2.Slot";
        var t = a.Require(name);
        Assert.Equal(t.RowCount, b.Require(name).RowCount);
        for (int row = 0; row < t.RowCount; row++)
            Assert.True(Bytes(a, name, row, 40, 8) == Bytes(b, name, row, 40, 8), $"hotbar slot row {row} +40 changed");
    }

    /// <summary>
    /// The general rule: a field whose value was past the end of the character data in the save as
    /// read is not a pointer, so after an item-only edit it holds exactly the same value.
    /// Item adds only append rows, so existing rows keep their index.
    /// </summary>
    private static int AssertPastEndFieldsKept(NewAgeBlob a, NewAgeBlob b)
    {
        int checkedFields = 0;
        var changed = new List<string>();
        ulong limit = a.DataSize;
        foreach (var t in a.Tables)
        {
            if (t.Name == "core.v0.EntityId" || t.RowLength < 8 || !b.ByName.TryGetValue(t.Name, out var u)) continue;
            // Container data +0 packs the slot and item counts of a bag; adding items changes it on purpose.
            if (t.Name == "game.inventory.v1.ContainerDataComponent") continue;
            Assert.True(u.RowCount >= t.RowCount, t.Name + " lost rows");
            for (int row = 0; row < t.RowCount; row++)
            {
                var ra = a.Row(t.Name, row);
                var rb = b.Row(t.Name, row);
                for (int off = 0; off + 8 <= t.RowLength; off += 8)
                {
                    ulong v = BitConverter.ToUInt64(ra.Slice(off, 8));
                    if (v == ulong.MaxValue || v <= limit) continue;
                    checkedFields++;
                    ulong w = BitConverter.ToUInt64(rb.Slice(off, 8));
                    if (v != w) changed.Add($"{t.Name} row {row} +{off}: {v} -> {w}");
                }
            }
        }
        Assert.True(changed.Count == 0, string.Join("\n", changed.Take(20)));
        return checkedFields;
    }

    [Fact]
    public void Wyll_one_item_keeps_the_shapeshift_enum_tables()
    {
        string written = Export(Wyll117, "RootFix Wyll One", l => new[] { Items(l, "Shadowheart", "OBJ_Potion_Healing:1") });
        AssertEnumTablesKept(Blob(Wyll117), Blob(written));
    }

    [Fact]
    public void Wyll_many_items_keeps_enum_tables_hotbar_flags_and_every_past_end_field()
    {
        string written = Export(Wyll117, "RootFix Wyll Many", l => new[] { Items(l, "Shadowheart", Many), Items(l, "Wyll", Many), Items(l, "Astarion", Many) });
        var a = Blob(Wyll117);
        var b = Blob(written);
        AssertEnumTablesKept(a, b);
        AssertHotbarFlagsKept(a, b);
        Assert.True(AssertPastEndFieldsKept(a, b) > 1000);
    }

    [Fact]
    public void Wyll_repeat_edit_keeps_hotbar_flags()
    {
        // v1.0.3 changed Shadowheart's first hotbar slot flag (row 19) on the second chained edit.
        string first = Export(Wyll117, "RootFix Wyll Repeat 1", l => new[] { Items(l, "Shadowheart", "OBJ_Potion_Healing:2") });
        string second = Export(first, "RootFix Wyll Repeat 2", l => new[] { Items(l, "Wyll", "OBJ_Potion_Healing:5", "WPN_Longsword_1:1", "ARM_Shield_D:1") });
        var a = Blob(Wyll117);
        var b = Blob(second);
        AssertHotbarFlagsKept(a, b);
        AssertEnumTablesKept(a, b);
        AssertPastEndFieldsKept(Blob(first), b);
    }

    [Fact]
    public void Last_Light_many_items_keeps_hotbar_flags_and_every_past_end_field()
    {
        // v1.0.3 changed Gale's hotbar slot flags (rows 4, 8, 33, 58) and rows 309 and 454 here.
        string written = Export(LastLight, "RootFix Last Light Many", l => new[] { Items(l, "Bard", Many), Items(l, "Shadowheart", Many), Items(l, "Karlach", Many) });
        var a = Blob(LastLight);
        var b = Blob(written);
        AssertHotbarFlagsKept(a, b);
        AssertEnumTablesKept(a, b);
        Assert.True(AssertPastEndFieldsKept(a, b) > 1000);
    }

    [Fact]
    public void Last_Light_many_items_keeps_every_past_end_field()
    {
        // The general rule on its own, checked before any table-specific assertion.
        string written = Export(LastLight, "RootFix Last Light General", l => new[] { Items(l, "Bard", Many), Items(l, "Shadowheart", Many), Items(l, "Karlach", Many) });
        Assert.True(AssertPastEndFieldsKept(Blob(LastLight), Blob(written)) > 1000);
    }

    [Fact]
    public void Tav_many_items_keeps_the_recipe_flag()
    {
        // v1.0.3 changed recipe row 0 +16 (ALCH_Potion_Healing_RoguesMorsel) from 0 to 0xb0 here.
        string written = Export(TavBv, "RootFix Tav Many", l => new[] { Items(l, "Tav Test", Many), Items(l, "Shadowheart", Many), Items(l, "Lae'zel", Many) });
        var a = Blob(TavBv);
        var b = Blob(written);
        AssertRecipeFlagsKept(a, b);
        AssertStateFieldsKept(a, b);
        AssertHotbarFlagsKept(a, b);
        AssertPastEndFieldsKept(a, b);
        // The custom character's binary visual record (88 bytes) was dropped and its pointer left
        // past the end of the data.
        Assert.True(AssertVisualRecordsKept(a, b) > 100);
    }

    [Fact]
    public void Last_Light_repeat_adds_keep_shapeshift_state_fields()
    {
        // v1.0.3 changed State +88, +96, +160, +200, +312 and EAbility/EArmorType rows on repeat 2.
        string first = Export(LastLight, "RootFix Last Light Repeat 1", l => new[] { Items(l, "Bard", "OBJ_Potion_Healing:2") });
        string second = Export(first, "RootFix Last Light Repeat 2", l => new[] { Items(l, "Shadowheart", "OBJ_Potion_Healing:5", "WPN_Longsword_1:1", "ARM_Shield_D:1") });
        var a = Blob(LastLight);
        var b = Blob(second);
        AssertStateFieldsKept(a, b);
        AssertEnumTablesKept(a, b);
        AssertHotbarFlagsKept(a, b);
        AssertRecipeFlagsKept(a, b);
    }

    [Fact]
    public void Rosymorn_repeat_adds_keep_portrait_images_and_state_fields()
    {
        // v1.0.3 changed the last 4 bytes of Wyll's portrait (icon row 2) from repeat 4 on, and
        // State +320/+416 and ECharacterFootStepsType from repeat 2 on.
        var steps = new (string Who, string[] Items, int? Gold)[]
        {
            ("Averin", new[] { "OBJ_Potion_Healing:2" }, null),
            ("Shadowheart", new[] { "OBJ_Potion_Healing:5", "WPN_Longsword_1:1", "ARM_Shield_D:1" }, null),
            ("Lae'zel", new[] { "OBJ_Potion_Healing:2" }, 300),
            ("Averin", new[] { "OBJ_Potion_Healing:5", "WPN_Longsword_1:1", "ARM_Shield_D:1" }, null),
        };
        string cur = Rosymorn;
        int n = 0;
        foreach (var s in steps)
        {
            n++;
            cur = Export(cur, "RootFix Rosymorn Repeat " + n, l =>
            {
                var e = Items(l, s.Who, s.Items);
                if (s.Gold != null) e.Gold = s.Gold;
                return new[] { e };
            });
        }
        var a = Blob(Rosymorn);
        var b = Blob(cur);
        Assert.True(AssertPortraitsKept(a, b) > 0);
        AssertStateFieldsKept(a, b);
        AssertEnumTablesKept(a, b);
        AssertHotbarFlagsKept(a, b);
    }

    [Fact]
    public void Past_end_fields_are_non_pointer_sites_until_the_editor_writes_them()
    {
        var blob = Blob(Wyll117);
        var state = blob.Require("game.shapeshift.v6.State");
        var hotbar = blob.Require("game.hotbar.v2.Slot");
        var plain = blob.NonPointerSites();
        ulong limit = blob.DataSize;
        int seen = 0;
        foreach (var t in new[] { state, hotbar })
        {
            ulong start = (ulong)(t.Start - NewAgeBlob.HeaderLength);
            for (int row = 0; row < t.RowCount; row++)
                for (int off = 0; off + 8 <= t.RowLength; off += 8)
                {
                    ulong v = blob.ReadU64(t.Name, row, off);
                    if (v == ulong.MaxValue || v <= limit) continue;
                    Assert.Contains(start + (ulong)(row * t.RowLength + off), plain);
                    seen++;
                }
        }
        Assert.True(seen > 0);
        // Hotbar +40 is a flag field and is never a pointer, whatever it holds.
        ulong hb = (ulong)(hotbar.Start - NewAgeBlob.HeaderLength);
        for (int row = 0; row < hotbar.RowCount; row++)
            Assert.Contains(hb + (ulong)(row * hotbar.RowLength + 40), plain);

        // A past-end field the editor overwrites is no longer treated as plain once the indexes rebuild.
        // Use a table with no table-specific guard (ArchetypeComponent +24 is past the end in every save).
        var arch = blob.Require("game.ai.combat.v0.ArchetypeComponent");
        int r0 = -1; const int o0 = 24;
        for (int row = 0; row < arch.RowCount && r0 < 0; row++)
        {
            ulong v = blob.ReadU64(arch.Name, row, o0);
            if (v != ulong.MaxValue && v > limit) r0 = row;
        }
        Assert.True(r0 >= 0);
        ulong site = (ulong)(arch.Start - NewAgeBlob.HeaderLength) + (ulong)(r0 * arch.RowLength + o0);
        Assert.Contains(site, blob.NonPointerSites());
        var bytes = new byte[8];
        BitConverter.GetBytes((ulong)40).CopyTo(bytes, 0);
        blob.WriteData(site, bytes);
        blob.PackWorkingLayout();
        arch = blob.Require("game.ai.combat.v0.ArchetypeComponent");
        ulong moved = (ulong)(arch.Start - NewAgeBlob.HeaderLength) + (ulong)(r0 * arch.RowLength + o0);
        Assert.DoesNotContain(moved, blob.NonPointerSites());
    }
}
