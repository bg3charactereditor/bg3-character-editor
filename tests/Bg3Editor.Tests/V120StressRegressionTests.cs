using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// Regressions found by the v1.2.0 stress test.
/// 1. Wyll campaign "Wilderness - 1h 17m": the field at +504 of a shapeshift State row is not a
///    pointer, but the pointer rewrite treated it as one when its value equalled the old address of a
///    moved Wielding row. Some combined edits were refused ("A removed item is still referenced ...
///    in game.shapeshift.v6.State"); others were written with that field changed.
/// 2. Nautiloid "A Nautiloid in Hell - 0h 08m": Equip it for me refused with the internal message
///    "This save is missing the 'game.inventory.v0.WieldedComponent' character table."
/// </summary>
public class V120StressRegressionTests
{
    private const string Wyll117 = "/tmp/bg3-test-saves/wyll-wild117/wyll-wild117.lsv";

    private static List<ulong> StateField504(string lsv)
    {
        var blob = new SaveService().Load(lsv).CharacterData!;
        var t = blob.Require("game.shapeshift.v6.State");
        var values = new List<ulong>();
        for (int row = 0; row < t.RowCount; row++)
            values.Add(BitConverter.ToUInt64(blob.Row(t.Name, row)[504..512]));
        return values;
    }

    private static CharacterEdit GearEdit(LoadedSave loaded, string who, string buildId, string stage, bool equip, params string[] addTags)
    {
        var m = loaded.Characters.Single(c => c.DisplayName == who);
        var build = GearSetCatalog.FindBuild(buildId)!;
        var set = build.Set(stage)!;
        var (templates, stats) = GearInventoryReader.Carried(loaded, m);
        var ctx = new GearCharacterContext { Name = m.DisplayName, ClassName = m.ClassName ?? "", Level = m.Level, EntitledLevel = m.EntitledLevel, BaseAbilities = m.BaseAbilities.ToArray(), AbilityBonuses = m.AbilityBonuses.ToArray(), OwnedTemplates = templates, OwnedStats = stats, Equip = GearEquipSetup.Character(loaded, m) };
        var preview = GearPreviewBuilder.Build(build, set, ctx);
        foreach (var row in preview.Rows.Where(r => !r.Empty && !r.Consumable && r.Available)) row.Checked = true;
        var main = preview.Rows.FirstOrDefault(r => r.Slot == "meleeMain");
        var off = preview.Rows.FirstOrDefault(r => r.Slot == "meleeOff");
        if (main?.Selected?.IsTwoHanded == true && main.Checked && off != null) off.Checked = false;
        GearPreviewBuilder.Refresh(preview, ctx, resetTicks: false);
        var edit = new CharacterEdit { EntityId = m.EntityId, AddedItems = GearEquipSetup.CheckedAdditions(preview, equip) };
        if (equip) edit.EquipKeepTemplates = GearEquipSetup.KeepTemplates(preview);
        if (addTags.Length > 0) { edit.AddedTags = addTags.ToList(); edit.ConfirmStoryTags = true; }
        return edit;
    }

    [Theory, Trait("Category", "Core")]
    [InlineData("Shadowheart", "ACT1_DEN_FAITHWARDEN", "NOBLE")]
    [InlineData("Astarion", "NOBLE")]
    [InlineData("Shadowheart", "NOBLE")]
    public void Wyll_campaign_combined_equip_keeps_the_shapeshift_state_field(string other, string tag1, string? tag2 = null)
    {
        Assert.True(File.Exists(Wyll117), "missing " + Wyll117);
        string before = EquipFixtures.Sha(Wyll117);
        var loaded = new SaveService().Load(Wyll117);
        var tags = tag2 == null ? new[] { tag1 } : new[] { tag1, tag2 };
        var request = new SaveEditRequest { NewSaveName = "Regression Wyll" };
        request.Characters.Add(GearEdit(loaded, "Wyll", "warlock-blade", "early", true, tags));
        request.Characters.Add(GearEdit(loaded, other, other == "Astarion" ? "multi-gloomstalker-assassin" : "cleric-life", "early", true));
        var result = new SaveService().Export(Wyll117, request, EquipFixtures.Temp("backup"), EquipFixtures.Temp("story"));
        string written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        Assert.Equal(StateField504(Wyll117), StateField504(written));
        Assert.Equal(before, EquipFixtures.Sha(Wyll117));
    }

    [Fact, Trait("Category", "Core")]
    public void Nautiloid_equip_refusal_explains_itself_and_writes_nothing()
    {
        string naut = SampleSaves.FindNautiloidSave()!;
        Assert.False(string.IsNullOrWhiteSpace(naut));
        string before = EquipFixtures.Sha(naut);
        var loaded = new SaveService().Load(naut);
        Assert.False(loaded.CharacterData!.ByName.ContainsKey(ItemEquipper.Wielded));
        var request = new SaveEditRequest { NewSaveName = "Regression Nautiloid" };
        request.Characters.Add(GearEdit(loaded, "Tav Test", "fighter-two-handed", "early", true));
        string story = EquipFixtures.Temp("story");
        var ex = Assert.Throws<SaveFormatException>(() => new SaveService().Export(naut, request, EquipFixtures.Temp("backup"), story));
        Assert.Contains("Equip it for me can't be used on this save yet", ex.Message);
        Assert.Contains("Nothing was written", ex.Message);
        Assert.DoesNotContain("WieldedComponent", ex.Message);
        Assert.Empty(Directory.GetFileSystemEntries(story));
        Assert.Equal(before, EquipFixtures.Sha(naut));
    }

    [Fact, Trait("Category", "Core")]
    public void Nautiloid_gear_set_without_equip_still_saves()
    {
        string naut = SampleSaves.FindNautiloidSave()!;
        var loaded = new SaveService().Load(naut);
        var request = new SaveEditRequest { NewSaveName = "Regression Nautiloid Bags" };
        request.Characters.Add(GearEdit(loaded, "Tav Test", "fighter-two-handed", "early", false));
        var result = new SaveService().Export(naut, request, EquipFixtures.Temp("backup"), EquipFixtures.Temp("story"));
        Assert.Equal(result.ItemsRequested, result.ItemsAdded);
        Assert.True(result.ItemsAdded > 0);
    }
}
