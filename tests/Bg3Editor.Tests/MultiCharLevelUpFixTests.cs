using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Tests.V130MergeCrossFeatureTests;

namespace Bg3Editor.Tests;

/// <summary>
/// Multi-character level-up fix. When one character's level-up moves the CanLevelUpComponent table to the end of
/// the character data, a side array written just before it (a new class list, a selector list) ends exactly where
/// that table starts. When a second character in the same save then finished its last offered level, its
/// CanLevelUp row was dropped and that end offset was mistaken for a pointer to the dropped row: the save was
/// refused ("A removed item is still referenced ... in game.stats.v0.ClassesComponent") or the class list was
/// damaged ("This character's class list is not a verified layout"). Found on the Act 3 test saves Skip B and
/// Skip C (copies in BG3_ACT3_SAVES, default <BG3_TEST_SAVES_ROOT>/revisions/multi-char-levelup-fix/saves).
/// </summary>
public sealed class MultiCharLevelUpFixTests
{
    private static string? Act3(string n)
    {
        var dir = Environment.GetEnvironmentVariable("BG3_ACT3_SAVES");
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(dir)) names.Add(Path.Combine(dir, n + ".lsv"));
        names.Add($"/mnt/act3-saves/{n}.lsv");
        names.Add(TestData.Root + $"/revisions/multi-char-levelup-fix/saves/{n}.lsv");
        return names.FirstOrDefault(File.Exists);
    }

    private static string Require(string n) => Act3(n) ?? throw new Xunit.Sdk.XunitException($"Act 3 test save {n} missing");

    private static string Canon(LoadedSave s, string who) =>
        string.Join("\n", LevelUpCanonical.Lines(s.CharacterData!, Named(s, who).EntityIndex));

    private static List<LevelUpPick> Plan(LevelUpWriter.State st, string path)
    {
        var picks = new List<LevelUpPick>();
        var used = new HashSet<string>(st.History.Where(h => h.FeatId != LevelUpRecords.EmptyGuid).Select(h => h.FeatId), StringComparer.OrdinalIgnoreCase);
        var usedChoices = new HashSet<string>(st.History.SelectMany(h => h.Choices).SelectMany(c => c.Values), StringComparer.Ordinal);
        var steps = path.Split('>');
        while (st.Level + picks.Count < 12)
        {
            int nextLevel = st.Level + picks.Count + 1;
            string cls = steps.Length > 1 && nextLevel >= 3 ? steps[1] : steps[0];
            var step = LevelUpWriter.NextStep(st, picks, LevelUpRules.ResolveClass(cls), null);
            if (!step.Writable) break;
            var p = new LevelUpPick { ClassId = step.ClassId };
            if (step.NeedsSubclass)
            {
                var sub = step.SubclassChoices.FirstOrDefault(x => step.SubclassChoiceLevels.Any(c => c.SubclassId.Equals(x.Id, StringComparison.OrdinalIgnoreCase))) ?? step.SubclassChoices.First();
                p = new LevelUpPick { ClassId = step.ClassId, SubclassId = sub.Id };
            }
            if (step.NeedsFeat)
            {
                var f = step.FeatChoices.First(x => !used.Contains(x.Id) && !x.Id.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase) && LevelUpTable.FeatGroups(x.Id).Count == 0);
                used.Add(f.Id);
                p = new LevelUpPick { ClassId = p.ClassId, SubclassId = p.SubclassId, FeatId = f.Id };
            }
            // Levels to 12: a level can have several selector groups; picks are listed group after group.
            var opts = new List<string>();
            foreach (var g in step.GroupsFor(p.SubclassId, p.FeatId))
            {
                var take = g.Options.Where(x => !usedChoices.Contains(x) && !opts.Contains(x)).Take(g.Count).ToList();
                foreach (var x in take) usedChoices.Add(x);
                opts.AddRange(take);
            }
            if (opts.Count > 0)
                p = new LevelUpPick { ClassId = p.ClassId, SubclassId = p.SubclassId, FeatId = p.FeatId, Choices = opts };
            picks.Add(p);
        }
        return picks;
    }

    private static List<LevelUpPick> Picks(LoadedSave s, string who, string spec) =>
        spec.Contains(':') && !spec.Contains('>')
            ? new List<LevelUpPick> { LevelUpRules.ParsePick(spec, null) }
            : Plan(LevelUpWriter.ReadState(s.CharacterData!, Named(s, who).EntityIndex), spec);

    private static string Export(SaveService svc, string cur, string dir, string tag, IEnumerable<(string Who, string Spec)> edits, bool raiseLevel)
    {
        var s = svc.Load(cur);
        var req = new SaveEditRequest();
        foreach (var (who, spec) in edits)
        {
            var m = Named(s, who);
            var e = new CharacterEdit { EntityId = m.EntityId };
            if (raiseLevel) e.Level = 12;
            e.LevelUps.AddRange(Picks(s, who, spec));
            req.Characters.Add(e);
        }
        return Written(svc.Export(cur, req, Path.Combine(dir, "b-" + tag), Path.Combine(dir, "story")));
    }

    private static string Classes(LoadedSave s, string who) =>
        string.Join(", ", LevelUpRecords.ReadClasses(s.CharacterData!, Named(s, who).EntityIndex).Select(c => LevelUpRules.ClassName(c.ClassId) + " " + c.Level));

    /// <summary>Levels several characters in one save and checks each one's records against levelling them one save at a time.</summary>
    private static void PairMatchesSequential(string n, (string Who, string Spec)[] who, bool raiseLevel)
    {
        using var dir = new TempDir();
        var svc = new SaveService();
        var src = CopySave(dir, Require(n), "Multi " + n);
        var hash = SHA256.HashData(File.ReadAllBytes(src));

        var pair = Export(svc, src, dir.Path, "pair", who, raiseLevel);
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(src)));
        AssertValidPackage(pair);
        string seq = src;
        for (int i = 0; i < who.Length; i++) seq = Export(svc, seq, dir.Path, "seq" + i, new[] { who[i] }, raiseLevel);
        AssertValidPackage(seq);

        var p = svc.Load(pair);
        var q = svc.Load(seq);
        p.CharacterData!.VerifyGameLayout();
        foreach (var (name, _) in who)
        {
            Assert.Equal(Canon(q, name), Canon(p, name));
            Assert.Equal("", LevelUpWriter.ReadState(p.CharacterData!, Named(p, name).EntityIndex).Problem);
            Assert.Equal(Named(q, name).Level, Named(p, name).Level);
            Assert.Equal(Classes(q, name), Classes(p, name));
        }
        // Characters that were not levelled keep their records.
        var orig = svc.Load(src);
        foreach (var m in orig.Characters.Where(c => !who.Any(w => w.Who == c.DisplayName)))
            Assert.Equal(Canon(orig, m.DisplayName), Canon(p, m.DisplayName));
    }

    [Theory, Trait("Category", "Core")]
    [InlineData("B")]
    [InlineData("C")]
    public void Shadowheart_and_Gale_take_Fighter_together_with_Level_raised(string n) =>
        PairMatchesSequential(n, new[] { ("Shadowheart", "Fighter:::Duelling"), ("Gale", "Fighter:::Duelling") }, true);

    [Theory, Trait("Category", "Core")]
    [InlineData("B")]
    [InlineData("C")]
    public void Shadowheart_and_Gale_take_Fighter_together_without_Level_change(string n) =>
        PairMatchesSequential(n, new[] { ("Shadowheart", "Fighter:::Duelling"), ("Gale", "Fighter:::Duelling") }, false);

    [Fact, Trait("Category", "Core")]
    public void Different_classes_together_Wizard_spells_plus_Fighter_multiclass() =>
        PairMatchesSequential("B", new[] { ("Gale", "Wizard:Evocation::Burning Hands+Chromatic Orb"), ("Shadowheart", "Fighter:::Duelling") }, true);

    [Fact, Trait("Category", "Core")]
    public void Different_classes_together_same_class_Barbarian_plus_Wizard() =>
        PairMatchesSequential("B", new[] { ("Karlach", "Barbarian"), ("Gale", "Wizard:Evocation::Burning Hands+Chromatic Orb") }, true);

    [Fact, Trait("Category", "Core")]
    public void Three_characters_together_with_different_classes() =>
        PairMatchesSequential("B", new[] { ("Shadowheart", "Fighter:::Duelling"), ("Gale", "Wizard:Evocation::Burning Hands+Chromatic Orb"), ("Karlach", "Barbarian") }, true);

    // Skip C is the save that exposed the passive-name zero-byte bug, so it stays in the core set.
    [Fact, Trait("Category", "Core")]
    public void Every_non_Fighter_character_takes_Fighter_in_one_save_C() =>
        Every_non_Fighter_character_takes_Fighter_in_one_save("C");

    [Fact, Trait("Category", "Release")]
    public void Every_non_Fighter_character_takes_Fighter_in_one_save_B() =>
        Every_non_Fighter_character_takes_Fighter_in_one_save("B");

    private void Every_non_Fighter_character_takes_Fighter_in_one_save(string n)
    {
        using var dir = new TempDir();
        var svc = new SaveService();
        var src = CopySave(dir, Require(n), "All " + n);
        var s = svc.Load(src);
        var who = s.Characters
            .Where(m => LevelUpWriter.ReadState(s.CharacterData!, m.EntityIndex) is { Problem: "" } st && st.Classes.All(c => !LevelUpRules.ClassName(c.ClassId).Equals("Fighter", StringComparison.OrdinalIgnoreCase)))
            .Select(m => (m.DisplayName, "Fighter:::Duelling")).ToArray();
        Assert.True(who.Length >= 7, "expected many non-Fighter characters, got " + who.Length);
        PairMatchesSequential(n, who, true);
    }

    [Theory, Trait("Category", "Core")]
    [InlineData("Lae'zel", "Fighter", 12)]      // all classes: every Fighter level is written now
    [InlineData("Karlach", "Barbarian", 12)]    // levels to 12: Berserker 8-12 are written now
    [InlineData("Shadowheart", "Cleric", 12)]   // Trickery 4 and 10 cantrips
    [InlineData("Gale", "Wizard", 12)]          // Wizard 3-12 Evocation
    [InlineData("Gale", "Wizard>Fighter", 12)]  // all classes: Fighter 1-10 after Wizard 2
    public void Several_levels_in_one_go_match_one_level_per_save(string who, string path, int expectedLevel)
    {
        using var dir = new TempDir();
        var svc = new SaveService();
        var src = CopySave(dir, Require("B"), "To12 " + who);
        var s = svc.Load(src);
        var picks = Plan(LevelUpWriter.ReadState(s.CharacterData!, Named(s, who).EntityIndex), path);
        Assert.Equal(expectedLevel, 1 + picks.Count);

        var one = Export(svc, src, dir.Path, "one", new[] { (who, path) }, true);
        AssertValidPackage(one);
        string cur = src;
        for (int i = 0; i < picks.Count; i++)
        {
            var cs = svc.Load(cur);
            var m = Named(cs, who);
            var req = new SaveEditRequest();
            var e = new CharacterEdit { EntityId = m.EntityId, Level = 12 };
            e.LevelUps.Add(picks[i]);
            req.Characters.Add(e);
            cur = Written(svc.Export(cur, req, Path.Combine(dir.Path, "s" + i), Path.Combine(dir.Path, "story")));
        }
        var a = svc.Load(one);
        a.CharacterData!.VerifyGameLayout();
        Assert.Equal(expectedLevel, Named(a, who).Level);
        Assert.Equal(Canon(svc.Load(cur), who), Canon(a, who));
    }

    [Theory, Trait("Category", "Release")]
    [InlineData("Lae'zel", "Fighter", "Shadowheart", "Cleric")]
    [InlineData("Gale", "Wizard>Fighter", "Shadowheart", "Cleric")]
    public void Two_characters_each_take_several_levels_in_one_save(string a, string ap, string b, string bp) =>
        PairMatchesSequential("B", new[] { (a, ap), (b, bp) }, true);
}
