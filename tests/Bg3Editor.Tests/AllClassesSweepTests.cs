using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Tests.V130MergeCrossFeatureTests;

namespace Bg3Editor.Tests;

/// <summary>
/// All classes: every class/subclass path the generated level-up table unlocks, levelled from the character's
/// current level to 12 (or to the first refused level) in one edit, then read back and checked with the editor's
/// own layout and integrity checks. Source saves: Act 3 Skip B (BG3_ACT3_SAVES or /mnt/act3-saves) and three
/// game-made saves with Sorcerer, Bard and Monk characters (BG3_EXTRA_SAVES or /mnt/extra-saves).
/// </summary>
[Trait("Category", "Release")]
public sealed class AllClassesSweepTests
{
    private static string? SavePath(string key)
    {
        var names = new List<string>();
        foreach (var env in new[] { "BG3_ACT3_SAVES", "BG3_EXTRA_SAVES" })
            if (Environment.GetEnvironmentVariable(env) is string d && d.Length > 0) names.Add(Path.Combine(d, key + ".lsv"));
        names.Add($"/mnt/act3-saves/{key}.lsv");
        names.Add($"/mnt/extra-saves/{key}.lsv");
        names.Add(TestData.Root + $"/revisions/multi-char-levelup-fix/saves/{key}.lsv");
        names.Add(TestData.Root + $"/revisions/all-classes/research-canon/{key}.lsv");
        return names.FirstOrDefault(File.Exists);
    }

    /// <summary>Plans every level like the UI would: the named subclass, the first unused no-choice feat, the first unused options.</summary>
    internal static (List<LevelUpPick> Picks, string Stop) Plan(LevelUpWriter.State st, string path, string subclass)
    {
        var picks = new List<LevelUpPick>();
        var used = new HashSet<string>(st.History.Where(h => h.FeatId != LevelUpRecords.EmptyGuid).Select(h => h.FeatId), StringComparer.OrdinalIgnoreCase);
        var usedChoices = new HashSet<string>(st.History.SelectMany(h => h.Choices).SelectMany(c => c.Values), StringComparer.Ordinal);
        // Skill picks and Expertise picks made earlier in this edit.
        var proficient = new HashSet<string>(st.Proficient ?? new HashSet<string>(), StringComparer.Ordinal);
        var expert = new HashSet<string>(st.Expert ?? new HashSet<string>(), StringComparer.Ordinal);
        var usedNonSkill = new HashSet<string>(usedChoices.Where(x => !LevelUpChoiceRules.SkillNamesInGameOrder.Contains(x)), StringComparer.Ordinal);
        var steps = path.Split('>');
        while (st.Level + picks.Count < 12)
        {
            int nextLevel = st.Level + picks.Count + 1;
            string cls = steps.Length > 1 && nextLevel >= 3 ? steps[1] : steps[0];
            var step = LevelUpWriter.NextStep(st, picks, LevelUpRules.ResolveClass(cls), null);
            if (!step.Writable) return (picks, step.Reason);
            var p = new LevelUpPick { ClassId = step.ClassId };
            if (step.NeedsSubclass)
            {
                // The named subclass is for the path's last class; an earlier class takes its first offered subclass.
                var sub = cls != steps[^1] ? step.SubclassChoices.FirstOrDefault()
                    : step.SubclassChoices.FirstOrDefault(x => subclass.Length > 0 && x.DisplayName.Contains(subclass, StringComparison.OrdinalIgnoreCase));
                if (sub == null) return (picks, step.ClassName + " " + step.ClassLevel + ": " + subclass + " is not offered. " + step.Reason);
                p = new LevelUpPick { ClassId = step.ClassId, SubclassId = sub.Id };
            }
            if (step.NeedsFeat)
            {
                var f = step.FeatChoices.First(x => !used.Contains(x.Id) && !x.Id.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase) && LevelUpTable.FeatGroups(x.Id).Count == 0);
                used.Add(f.Id);
                p = new LevelUpPick { ClassId = p.ClassId, SubclassId = p.SubclassId, FeatId = f.Id };
            }
            var opts = new List<string>();
            var newSkills = new List<string>();
            foreach (var g in step.GroupsFor(p.SubclassId, p.FeatId))
            {
                List<string> take;
                if (g.Kind == "Expertise")
                    // Expertise goes on a proficient skill (LevelUpWriter.ExpertiseRefusal).
                    take = g.Options.Where(x => (g.ProficientOnly ? proficient.Contains(x) : true) && !expert.Contains(x) && !opts.Contains(x)).Take(g.Count).ToList();
                else if (g.Kind == "Skill")
                    take = g.Options.Where(x => !proficient.Contains(x) && !opts.Contains(x)).Take(g.Count).ToList();
                else
                    take = g.Options.Where(x => !usedNonSkill.Contains(x) && !opts.Contains(x)).Take(g.Count).ToList();
                foreach (var x in take)
                {
                    if (g.Kind == "Expertise") expert.Add(x);
                    else if (g.Kind == "Skill") newSkills.Add(x);
                    else usedNonSkill.Add(x);
                }
                opts.AddRange(take);
            }
            proficient.UnionWith(newSkills); // usable for Expertise from the next level on
            if (opts.Count > 0) p = new LevelUpPick { ClassId = p.ClassId, SubclassId = p.SubclassId, FeatId = p.FeatId, Choices = opts };
            picks.Add(p);
        }
        return (picks, "");
    }

    private static string Classes(LoadedSave s, string who) =>
        string.Join(", ", LevelUpRecords.ReadClasses(s.CharacterData!, Named(s, who).EntityIndex).Select(c => LevelUpRules.ClassName(c.ClassId) + " " + c.Level));

    public static IEnumerable<object[]> Paths() => SweepCases.All.Select(c => new object[] { c.Save, c.Who, c.Path, c.Subclass, c.Expected, c.Stop });

    [Theory, MemberData(nameof(Paths))]
    public void Path_levels_to_the_table_limit_and_passes_integrity_checks(string save, string who, string path, string subclass, string expected, string stop)
    {
        var src0 = SavePath(save);
        if (src0 == null)
        {
            Assert.True(save != "B", "Act 3 test save Skip B missing");
            return; // extra game-made saves are optional
        }
        using var dir = new TempDir();
        var svc = new SaveService();
        var src = CopySave(dir, src0, "Sweep " + who);
        var hash = SHA256.HashData(File.ReadAllBytes(src));
        var loaded = svc.Load(src);
        var st = LevelUpWriter.ReadState(loaded.CharacterData!, Named(loaded, who).EntityIndex);
        var (picks, reason) = Plan(st, path, subclass);
        if (stop.Length == 0) Assert.Equal("", reason);
        else Assert.Contains(stop, reason);
        if (picks.Count == 0) { Assert.Equal(expected, Classes(loaded, who)); return; }

        var edit = new CharacterEdit { EntityId = Named(loaded, who).EntityId, Level = 12 };
        edit.LevelUps.AddRange(picks);
        var written = Written(svc.Export(src, new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "b"), Path.Combine(dir.Path, "story")));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(src)));
        AssertValidPackage(written);
        var after = svc.Load(written);
        after.CharacterData!.VerifyGameLayout();
        var st2 = LevelUpWriter.ReadState(after.CharacterData!, Named(after, who).EntityIndex);
        Assert.Equal("", st2.Problem);
        Assert.Equal(st.Level + picks.Count, st2.Level);
        Assert.Equal(expected, Classes(after, who));
        // Every written level reads back with the picks that were asked for.
        var newLevels = st2.History.Skip(st.Level).ToList();
        Assert.Equal(picks.Count, newLevels.Count);
        for (int i = 0; i < picks.Count; i++)
            Assert.Equal(picks[i].Choices.Concat(picks[i].Abilities).OrderBy(x => x, StringComparer.Ordinal),
                newLevels[i].Choices.Where(c => c.Kind != "Ability" || picks[i].Abilities.Count > 0).SelectMany(c => c.Values).Where(v => !v.StartsWith(" (replaces", StringComparison.Ordinal)).OrderBy(x => x, StringComparer.Ordinal));
    }
}

/// <summary>The sweep cases and what each path reaches (results/sweep-*.log in the all-classes revision).</summary>
public static class SweepCases
{
    public sealed record Case(string Save, string Who, string Path, string Subclass, string Expected, string Stop);
    public static readonly IReadOnlyList<Case> All = new Case[]
    {
        new("B", "Gale", "Wizard", "Abjuration", "Wizard 12", ""),
        new("B", "Gale", "Wizard", "Conjuration", "Wizard 12", ""),
        new("B", "Gale", "Wizard", "Divination", "Wizard 12", ""),
        new("B", "Gale", "Wizard", "Enchantment", "Wizard 12", ""),
        new("B", "Gale", "Wizard", "Evocation", "Wizard 12", ""),
        new("B", "Gale", "Wizard", "Illusion", "Wizard 12", ""),
        new("B", "Gale", "Wizard", "Necromancy", "Wizard 12", ""),
        new("B", "Gale", "Wizard", "Transmutation", "Wizard 12", ""),
        new("B", "Gale", "Wizard", "Bladesinging", "Wizard 12", ""),
        new("B", "Lae'zel", "Fighter", "Champion", "Fighter 12", ""),
        new("B", "Lae'zel", "Fighter", "Battle Master", "Fighter 12", ""),
        new("B", "Lae'zel", "Fighter", "Eldritch Knight", "Fighter 12", ""),
        new("B", "Lae'zel", "Fighter", "Arcane Archer", "Fighter 12", ""),
        new("B", "Karlach", "Barbarian", "Berserker", "Barbarian 12", ""),
        new("B", "Karlach", "Barbarian", "Wild Magic", "Barbarian 12", ""),
        new("B", "Karlach", "Barbarian", "Giants", "Barbarian 12", ""),
        new("B", "Karlach", "Barbarian", "Wildheart", "Barbarian 12", ""),
        new("B", "Astarion", "Rogue", "Thief", "Rogue 12", ""),
        new("B", "Astarion", "Rogue", "Assassin", "Rogue 12", ""),
        new("B", "Astarion", "Rogue", "Arcane Trickster", "Rogue 12", ""),
        new("B", "Astarion", "Rogue", "Swashbuckler", "Rogue 12", ""),
        new("B", "Jaheira", "Druid", "Land", "Druid 12", ""),
        new("B", "Jaheira", "Druid", "Moon", "Druid 12", ""),
        new("B", "Jaheira", "Druid", "Spores", "Druid 12", ""),
        new("B", "Jaheira", "Druid", "Stars", "Druid 12", ""),
        new("B", "Shadowheart", "Cleric", "", "Cleric 12", ""),
        new("B", "throwaway campaign", "Paladin", "", "Paladin 12", ""),
        new("B", "Minthara", "Paladin", "", "Paladin 12", ""),
        new("B", "Wyll", "Warlock", "", "Warlock 12", ""),
        new("B", "Lae'zel", "Fighter>Monk", "Open Hand", "Fighter 2, Monk 10", ""),
        new("B", "Lae'zel", "Fighter>Monk", "Shadow", "Fighter 2, Monk 10", ""),
        new("B", "Lae'zel", "Fighter>Monk", "Four Elements", "Fighter 2, Monk 10", ""),
        new("B", "Lae'zel", "Fighter>Monk", "Drunken", "Fighter 2, Monk 10", ""),
        new("B", "Karlach", "Barbarian>Wizard", "Divination", "Barbarian 2, Wizard 10", ""),
        new("B", "Halsin", "Druid>Barbarian", "Giants", "Druid 2, Barbarian 10", ""),
        new("B", "Gale", "Wizard>Fighter", "Champion", "Wizard 2, Fighter 10", ""),
        new("B", "Astarion", "Rogue>Druid", "Stars", "Rogue 2, Druid 10", ""),
        // Unlocked picks: multiclassing into Bard, Ranger, Rogue, Cleric, Paladin, Sorcerer and Warlock.
        new("B", "Karlach", "Barbarian>Bard", "Lore", "Barbarian 2, Bard 10", ""),
        new("B", "Lae'zel", "Fighter>Ranger", "Hunter", "Fighter 2, Ranger 10", ""),
        new("B", "Astarion", "Rogue>Ranger", "Swarmkeeper", "Rogue 2, Ranger 10", ""),
        new("B", "Halsin", "Druid>Ranger", "Gloom Stalker", "Druid 2, Ranger 10", ""),
        new("B", "Gale", "Wizard>Ranger", "Beast Master", "Wizard 2, Ranger 10", ""),
        new("B", "Shadowheart", "Cleric>Rogue", "Thief", "Cleric 2, Rogue 10", ""),
        new("B", "Gale", "Wizard>Cleric", "Life", "Wizard 2, Cleric 10", ""),
        new("B", "Jaheira", "Druid>Paladin", "Ancients", "Druid 2, Paladin 10", ""),
        new("B", "Astarion", "Rogue>Sorcerer", "Storm", "Rogue 2, Sorcerer 10", ""),
        new("B", "Karlach", "Barbarian>Warlock", "Fiend", "Barbarian 2, Warlock 10", ""),
        new("rosymorn", "Averin", "Sorcerer", "", "Sorcerer 12", ""),
        new("rosymorn", "Astarion", "Bard", "", "Bard 12", ""),
        new("bard7", "Bard", "Bard", "", "Bard 12", ""),
        new("honourtest", "Kaltizdat", "Monk", "", "Monk 11, Rogue 1", ""),
        new("honourtest", "Astarion", "Bard", "", "Bard 11, Paladin 1", ""),
    };
}
