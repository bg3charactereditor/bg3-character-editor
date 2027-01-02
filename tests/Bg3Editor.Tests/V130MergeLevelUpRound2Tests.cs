using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Tests.V130MergeCrossFeatureTests;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.3 merge with level-up round 2 (spell and fighting-style picks): level-ups that write spell and passive
/// selectors, combined in one save with a background change, skill swaps and a racial trait on the same
/// character, using the reference saves (copies). The skill reader and the level-up reader must keep
/// agreeing on saves that have spell and fighting-style selectors.
/// </summary>
public sealed class V130MergeLevelUpRound2Tests
{
    private const string RefCharacter = "Ref 1-Start";

    private static string? RefSave(int n)
    {
        var dir = Environment.GetEnvironmentVariable("BG3_LEVELUP_REFS");
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(dir)) names.Add(Path.Combine(dir, $"ref{n}", $"ref{n}.lsv"));
        names.Add($"/mnt/levelup-refsaves/ref{n}/ref{n}.lsv");
        names.Add(TestData.Root + $"/revisions/level-up-choices/refsaves/ref{n}/ref{n}.lsv");
        return names.FirstOrDefault(File.Exists);
    }

    private static string RequireRef(int n) => RefSave(n) ?? throw new Xunit.Sdk.XunitException($"reference save {n} missing");

    private static List<string> LevelChoices(LoadedSave save, PartyMember m, int level) =>
        LevelUpRecords.Read(save.CharacterData!, m.EntityIndex)[level - 1].Choices
            .Select(c => c.Kind + ":" + string.Join("+", c.Values)).ToList();

    [Fact, Trait("Category", "Core")]
    public void Wizard_two_with_spells_plus_background_skills_and_racial_trait_on_the_same_character()
    {
        using var dir = new TempDir();
        var copy = CopySave(dir, RequireRef(2), "Ref2 merge");
        var hash = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var me = Named(loaded, RefCharacter);
        Assert.Equal(1, me.Level);
        Assert.Equal("Arcana", Pick(me, "L1:P0:0"));
        Assert.Equal("History", Pick(me, "L1:P0:1"));

        var edit = new CharacterEdit
        {
            EntityId = me.EntityId,
            NewBackground = "Sage", ConfirmBackgroundChange = true,
            // Sage gives Arcana and History, so both class picks move (Insight is free once Acolyte is gone).
            SkillChanges = { new SkillChange("L1:P0:0", Skill("Investigation")), new SkillChange("L1:P0:1", Skill("Insight")) },
            AddedPassives = { "Dwarven Resilience" }, ConfirmRacialTraits = true
        };
        edit.LevelUps.Add(LevelUpRules.ParsePick("Wizard:Evocation::Burning Hands+Chromatic Orb", null));
        var result = service.Export(copy, new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.True(Directory.Exists(result.BackupFolder));
        var written = Written(result);
        AssertValidPackage(written);
        var after = service.Load(written);
        var me2 = Named(after, RefCharacter);
        Assert.Equal(2, me2.Level);
        Assert.Equal(BgId("Sage"), me2.BackgroundId, ignoreCase: true);
        Assert.Equal("Investigation", Pick(me2, "L1:P0:0"));
        Assert.Equal("Insight", Pick(me2, "L1:P0:1"));
        Assert.Contains(TraitId("Dwarven Resilience"), me2.ScriptPassives, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("", LevelUpWriter.ReadState(after.CharacterData!, me2.EntityIndex).Problem);

        // The new level's picks match the game's own Wizard 2 level-up in Ref 3.
        var game = service.Load(RequireRef(3));
        Assert.Equal(LevelChoices(game, Named(game, RefCharacter), 2), LevelChoices(after, me2, 2));
        Assert.Contains(LevelChoices(after, me2, 2), c => c.StartsWith("Spell:"));
    }

    [Fact, Trait("Category", "Core")]
    public void Fighter_one_with_Duelling_plus_a_skill_swap_on_the_same_character()
    {
        using var dir = new TempDir();
        var copy = CopySave(dir, RequireRef(3), "Ref3 merge");
        var hash = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var me = Named(loaded, RefCharacter);
        Assert.Equal(2, me.Level);

        var edit = new CharacterEdit { EntityId = me.EntityId, Level = 3, SkillChanges = { new SkillChange("L1:P0:0", Skill("Investigation")) } };
        edit.LevelUps.Add(LevelUpRules.ParsePick("Fighter:::Duelling", null));
        var result = service.Export(copy, new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.True(Directory.Exists(result.BackupFolder));
        var written = Written(result);
        AssertValidPackage(written);
        var after = service.Load(written);
        var me2 = Named(after, RefCharacter);
        Assert.Equal(3, me2.Level);
        Assert.Equal("Investigation", Pick(me2, "L1:P0:0"));
        Assert.Equal("History", Pick(me2, "L1:P0:1"));
        Assert.Equal(me.Skills!.Choices.Count, me2.Skills!.Choices.Count); // Fighter as a second class adds no skill picks
        var game = service.Load(RequireRef(4));
        Assert.Equal(LevelChoices(game, Named(game, RefCharacter), 3), LevelChoices(after, me2, 3));
        Assert.Contains(LevelChoices(after, me2, 3), c => c.StartsWith("Passive:"));
        // Levels 1 and 2 (including the Wizard spell picks) are untouched apart from the swapped skill.
        Assert.Equal(LevelChoices(loaded, me, 2), LevelChoices(after, me2, 2));
    }

    [Fact, Trait("Category", "Core")]
    public void Readers_agree_on_saves_with_spell_and_fighting_style_selectors()
    {
        foreach (int n in new[] { 2, 3, 4 })
        {
            var lsv = RequireRef(n);
            var save = new SaveService().Load(lsv);
            var me = Named(save, RefCharacter);
            Assert.True(me.Skills!.CanEdit, "ref" + n);
            var levels = LevelUpRecords.Read(save.CharacterData!, me.EntityIndex);
            Assert.Equal(me.Level, levels.Count);
            for (int i = 0; i < levels.Count; i++)
            {
                foreach (var (kind, readerKind) in new[] { (SkillChoiceKind.Proficiency, "Skill"), (SkillChoiceKind.Expertise, "Expertise") })
                {
                    var fromSkills = me.Skills.Choices.Where(c => c.CharacterLevel == i + 1 && c.Kind == kind).Select(c => SkillNames.Name(c.Skill)).OrderBy(x => x);
                    var fromLevels = levels[i].Choices.Where(c => c.Kind == readerKind).SelectMany(c => c.Values).OrderBy(x => x);
                    Assert.Equal(fromLevels, fromSkills);
                }
            }
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Chained_edits_level_up_then_skills_then_level_up_again()
    {
        using var dir = new TempDir();
        var copy = CopySave(dir, RequireRef(2), "Ref2 chain");
        var service = new SaveService();
        var me = Named(service.Load(copy), RefCharacter);

        var e1 = new CharacterEdit { EntityId = me.EntityId };
        e1.LevelUps.Add(LevelUpRules.ParsePick("Wizard:Evocation::Burning Hands+Chromatic Orb", null));
        var r1 = Written(service.Export(copy, new SaveEditRequest { Characters = { e1 } }, Path.Combine(dir.Path, "b1"), Path.Combine(dir.Path, "story")));
        var r2 = Written(service.Export(r1, new SaveEditRequest { Characters = { new CharacterEdit { EntityId = me.EntityId, SkillChanges = { new SkillChange("L1:P0:1", Skill("Medicine")) } } } },
            Path.Combine(dir.Path, "b2"), Path.Combine(dir.Path, "story")));
        var e3 = new CharacterEdit { EntityId = me.EntityId, Level = 3 };
        e3.LevelUps.Add(LevelUpRules.ParsePick("Fighter:::Duelling", null));
        var r3 = Written(service.Export(r2, new SaveEditRequest { Characters = { e3 } }, Path.Combine(dir.Path, "b3"), Path.Combine(dir.Path, "story")));
        foreach (var f in new[] { r1, r2, r3 }) AssertValidPackage(f);
        var end = service.Load(r3);
        var me3 = Named(end, RefCharacter);
        Assert.Equal(3, me3.Level);
        Assert.Equal("Arcana", Pick(me3, "L1:P0:0"));
        Assert.Equal("Medicine", Pick(me3, "L1:P0:1"));
        var game = service.Load(RequireRef(4));
        var g = Named(game, RefCharacter);
        Assert.Equal(LevelChoices(game, g, 2), LevelChoices(end, me3, 2));
        Assert.Equal(LevelChoices(game, g, 3), LevelChoices(end, me3, 3));
        Assert.Equal("", LevelUpWriter.ReadState(end.CharacterData!, me3.EntityIndex).Problem);
    }
}
