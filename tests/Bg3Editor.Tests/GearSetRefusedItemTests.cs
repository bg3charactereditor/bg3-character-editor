using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Tests.V130MergeCrossFeatureTests;

namespace Bg3Editor.Tests;

/// <summary>
/// Bhaalist Armour: on a PC with the game installed the editor refuses to add it (the new copy does not match a carried
/// armour's record), which stopped the whole save. The built-in gear sets and the build presets leave it out and use the
/// next alternative, with a note. The round trip adds the affected "late" gear sets to a Ref save, saves and reads back.
/// </summary>
[Trait("Category", "Core")]
public sealed class GearSetRefusedItemTests
{
    [Fact]
    public void No_gear_set_or_build_preset_offers_an_item_the_editor_refuses()
    {
        var gearItems = GearSetCatalog.Document.Builds.SelectMany(b => b.GearSets).SelectMany(s => s.Items.Concat(s.Items.SelectMany(i => i.Alternatives ?? new List<GearItem>())));
        Assert.All(gearItems, i => Assert.False(GearSetCatalog.RefusedTemplates.ContainsKey(i.Template), i.GameName));
        var presetItems = BuildPresetCatalog.All.SelectMany(b => b.GearSets).SelectMany(s => s.Items.Concat(s.Items.SelectMany(i => i.Alternatives ?? new List<GearItem>())));
        Assert.All(presetItems, i => Assert.False(GearSetCatalog.RefusedTemplates.ContainsKey(i.Template), i.GameName));
        // The armour slot that named it now holds the guide's next choice, with a note saying why.
        var late = GearSetCatalog.FindBuild("ranger-archer")!.Set("late")!;
        var armour = late.Items.Single(i => i.Slot == "armour");
        Assert.NotEqual("Bhaalist Armour", armour.GameName);
        Assert.Contains("Bhaalist Armour", armour.Note);
        Assert.Empty(GearSetCatalog.Validate(GearSetCatalog.Document));
    }

    public static IEnumerable<object[]> Sets() => new[] { "fighter-archer", "ranger-archer", "rogue-thief", "multi-gloomstalker-assassin" }.Select(x => new object[] { x });

    [Theory, MemberData(nameof(Sets))]
    public void Affected_late_gear_sets_add_and_read_back(string buildId)
    {
        var refs = BuildPresetTests.RefDir();
        if (refs == null) return;
        using var dir = new TempDir();
        var svc = new SaveService();
        var src = CopySave(dir, Path.Combine(refs, "Ref Base L1.lsv"), "Gear " + buildId);
        var hash = SHA256.HashData(File.ReadAllBytes(src));
        var loaded = svc.Load(src);
        var member = Named(loaded, "throwaway campaign");
        var build = GearSetCatalog.FindBuild(buildId)!;
        var ctx = new GearCharacterContext
        {
            Name = member.DisplayName, Level = member.Level, EntitledLevel = member.EntitledLevel,
            BaseAbilities = member.BaseAbilities.ToArray(), AbilityBonuses = member.AbilityBonuses.ToArray(),
        };
        var preview = GearPreviewBuilder.Build(build, build.Set("late")!, ctx);
        var adds = GearPreviewBuilder.CheckedAdditions(preview);
        Assert.NotEmpty(adds);
        var edit = new CharacterEdit { EntityId = member.EntityId, AddedItems = adds };
        var result = svc.Export(src, new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "b"), Path.Combine(dir.Path, "story"));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(src)));
        var written = Written(result);
        AssertValidPackage(written);
        Assert.Equal(adds.Count, result.ItemsAdded + result.SkippedItems.Sum(s => s.Count));
        var after = svc.Load(written);
        after.CharacterData!.VerifyGameLayout();
    }
}
