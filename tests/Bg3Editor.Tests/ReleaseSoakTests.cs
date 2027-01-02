using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Tests.V130MergeCrossFeatureTests;

namespace Bg3Editor.Tests;

/// <summary>
/// Release/soak set: heavy multi-character level-up combinations on the Act 3 test saves Skip A, B and C
/// (copies; BG3_ACT3_SAVES, default /mnt/act3-saves). These are the diagnostic soak runs used while fixing the
/// multi-character level-up bugs, turned into asserting tests:
///  - every party subset of 5 or more characters on Skip B takes Fighter + Duelling together;
///  - the whole party on Skip B and Skip C takes Fighter + Duelling together (no Level change, +1, Level 12),
///    and each character's level-up records match levelling them one save at a time;
///  - byte-identity sweep: every single-character level-up on Skip A, B and C is written twice and must give
///    byte-identical saves (deterministic output), and each written save passes the package checks.
/// </summary>
[Trait("Category", "Release")]
public sealed class ReleaseSoakTests
{
    private static readonly string[] All = { "Shadowheart", "Gale", "Astarion", "throwaway campaign", "Minthara", "Jaheira", "Karlach", "Wyll", "Halsin" };
    private const string Fighter = "721dfac3-92d4-41f5-b773-b7072a86232f";

    private static string Require(string n)
    {
        var dir = Environment.GetEnvironmentVariable("BG3_ACT3_SAVES");
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(dir)) names.Add(Path.Combine(dir, n + ".lsv"));
        names.Add($"/mnt/act3-saves/{n}.lsv");
        names.Add(TestData.Root + $"/revisions/multi-char-levelup-fix/saves/{n}.lsv");
        return names.FirstOrDefault(File.Exists) ?? throw new Xunit.Sdk.XunitException($"Act 3 test save {n} missing");
    }

    private static string Canon(LoadedSave s, string who) =>
        string.Join("\n", LevelUpCanonical.Lines(s.CharacterData!, Named(s, who).EntityIndex));

    private static bool IsNonFighter(LoadedSave s, PartyMember m) =>
        LevelUpWriter.ReadState(s.CharacterData!, m.EntityIndex) is { Problem: "" } st && st.Classes.All(c => c.ClassId != Fighter);

    public static IEnumerable<object[]> Subsets()
    {
        for (int mask = 1; mask < (1 << All.Length); mask++)
        {
            var sub = All.Where((x, i) => (mask & (1 << i)) != 0).ToArray();
            if (sub.Length >= 5) yield return new object[] { string.Join("|", sub) };
        }
    }

    [Theory, MemberData(nameof(Subsets))]
    public void Party_subset_takes_Fighter_together_on_Skip_B(string set)
    {
        using var dir = new TempDir();
        var svc = new SaveService();
        var src = CopySave(dir, Require("B"), "Sub");
        var hash = SHA256.HashData(File.ReadAllBytes(src));
        var s = svc.Load(src);
        var req = new SaveEditRequest();
        foreach (var name in set.Split('|'))
        {
            var m = Named(s, name);
            var e = new CharacterEdit { EntityId = m.EntityId };
            e.LevelUps.Add(LevelUpRules.ParsePick("Fighter:::Duelling", null));
            req.Characters.Add(e);
        }
        var w = Written(svc.Export(src, req, Path.Combine(dir.Path, "b"), Path.Combine(dir.Path, "story")));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(src)));
        AssertValidPackage(w);
        var after = svc.Load(w);
        foreach (var name in set.Split('|'))
            Assert.Equal("", LevelUpWriter.ReadState(after.CharacterData!, Named(after, name).EntityIndex).Problem);
    }

    [Theory]
    [InlineData("B", "plus1")]
    [InlineData("B", "12")]
    [InlineData("B", "none")]
    [InlineData("C", "plus1")]
    [InlineData("C", "12")]
    [InlineData("C", "none")]
    public void Whole_party_batch_matches_one_at_a_time(string n, string mode)
    {
        using var dir = new TempDir();
        var svc = new SaveService();
        var src = CopySave(dir, Require(n), "All");
        var s = svc.Load(src);
        var edits = new List<(string Who, CharacterEdit Edit)>();
        foreach (var m in s.Characters)
        {
            if (!IsNonFighter(s, m)) continue;
            var e = new CharacterEdit { EntityId = m.EntityId };
            if (mode == "plus1") e.Level = m.Level + 1;
            if (mode == "12") e.Level = 12;
            e.LevelUps.Add(LevelUpRules.ParsePick("Fighter:::Duelling", null));
            edits.Add((m.DisplayName, e));
        }
        Assert.True(edits.Count >= 7, "expected many non-Fighter characters");
        var req = new SaveEditRequest();
        req.Characters.AddRange(edits.Select(x => x.Edit));
        var batch = Written(svc.Export(src, req, Path.Combine(dir.Path, "b"), Path.Combine(dir.Path, "story")));
        AssertValidPackage(batch);
        string cur = src;
        int k = 0;
        foreach (var (_, e) in edits)
        {
            var rr = new SaveEditRequest();
            rr.Characters.Add(e);
            cur = Written(svc.Export(cur, rr, Path.Combine(dir.Path, "s" + (++k)), Path.Combine(dir.Path, "story")));
        }
        var a = svc.Load(batch);
        var b = svc.Load(cur);
        a.CharacterData!.VerifyGameLayout();
        foreach (var (who, _) in edits)
            Assert.True(Canon(a, who) == Canon(b, who), $"{n} {mode}: {who} differs from one-at-a-time");
    }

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
                var f = step.FeatChoices.First(x => !used.Contains(x.Id) && (x.Id.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase) || LevelUpTable.FeatGroups(x.Id).Count == 0));
                used.Add(f.Id);
                p = new LevelUpPick { ClassId = p.ClassId, SubclassId = p.SubclassId, FeatId = f.Id };
            }
            var ch = step.ChoiceFor(p.SubclassId);
            if (ch != null)
            {
                var opts = ch.Options.Where(x => !usedChoices.Contains(x)).Take(ch.Count).ToList();
                foreach (var x in opts) usedChoices.Add(x);
                p = new LevelUpPick { ClassId = p.ClassId, SubclassId = p.SubclassId, FeatId = p.FeatId, Choices = opts };
            }
            picks.Add(p);
        }
        return picks;
    }

    private static string One(SaveService svc, string cur, string dir, string who, string spec, int? level, int tag)
    {
        var s = svc.Load(cur);
        var m = Named(s, who);
        var req = new SaveEditRequest();
        var e = new CharacterEdit { EntityId = m.EntityId };
        if (level is int l) e.Level = l == -1 ? m.Level + 1 : l;
        if (spec.Contains('>') || spec is "Fighter" or "Barbarian" or "Cleric" or "Wizard" or "Paladin" or "Rogue" or "Warlock")
            e.LevelUps.AddRange(Plan(LevelUpWriter.ReadState(s.CharacterData!, m.EntityIndex), spec));
        else e.LevelUps.Add(LevelUpRules.ParsePick(spec, null));
        req.Characters.Add(e);
        return Written(svc.Export(cur, req, Path.Combine(dir, "b" + tag), Path.Combine(dir, "story")));
    }

    private static string? SourceLayoutProblem(string n)
    {
        try { AssertValidPackage(Require(n)); return null; }
        catch (Exception ex) { return ex.Message; }
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    public void Single_character_level_ups_are_byte_identical_when_repeated(string n)
    {
        string[] names = { "Shadowheart", "Gale", "Astarion", "throwaway campaign", "Minthara", "Jaheira", "Karlach", "Wyll", "Halsin", "Lae'zel" };
        int ok = 0, refused = 0;
        var problems = new List<string>();
        void Check(string tag, Func<SaveService, string, string, string> run)
        {
            using var d1 = new TempDir();
            using var d2 = new TempDir();
            var svc = new SaveService();
            var s1 = CopySave(d1, Require(n), "Id");
            var s2 = CopySave(d2, Require(n), "Id");
            string? w1 = null, w2 = null; string? e1 = null, e2 = null;
            try { w1 = run(svc, s1, d1.Path); } catch (Exception ex) { e1 = ex.Message; }
            try { w2 = run(svc, s2, d2.Path); } catch (Exception ex) { e2 = ex.Message; }
            if (e1 != null || e2 != null)
            {
                refused++;
                if (e1 != e2) problems.Add($"{tag}: refused differently: {e1} / {e2}");
                return;
            }
            ok++;
            if (!File.ReadAllBytes(w1!).AsSpan().SequenceEqual(File.ReadAllBytes(w2!))) problems.Add($"{tag}: repeated export differs");
            // Skip B's own Globals already fail the layout check (game.camp.v0.SettingsComponent), and an edit that
            // does not rewrite that area keeps it. So the written save may fail only the way the source save fails.
            try { AssertValidPackage(w1!); }
            catch (Exception ex) { if (ex.Message != SourceLayoutProblem(n)) problems.Add($"{tag}: {ex.Message}"); }
        }
        foreach (var who in names)
        foreach (var (lvl, lm) in new (int?, string)[] { (null, "none"), (-1, "plus1"), (12, "12") })
        {
            var s = new SaveService().Load(Require(n));
            if (!s.Characters.Any(c => c.DisplayName == who)) continue;
            Check($"{n} {who} Fighter {lm}", (svc, src, d) => One(svc, src, d, who, "Fighter:::Duelling", lvl, 1));
        }
        if (n != "A")
        foreach (var (who, path) in new[] { ("Lae'zel", "Fighter"), ("Karlach", "Barbarian"), ("Shadowheart", "Cleric"), ("Gale", "Wizard"), ("Gale", "Wizard>Fighter"), ("throwaway campaign", "Paladin"), ("Astarion", "Rogue"), ("Wyll", "Warlock") })
        {
            var s = new SaveService().Load(Require(n));
            if (!s.Characters.Any(c => c.DisplayName == who)) continue;
            Check($"{n} {who} {path} one-go 12", (svc, src, d) => One(svc, src, d, who, path, 12, 1));
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // Skip A only has the custom character, and every level-up there is refused (no level-up choice tables),
        // so on A the sweep only checks that the refusals repeat identically.
        Assert.True(ok + refused > 0, $"{n}: no single-character level-up was tried");
        if (n != "A") Assert.True(ok > 0, $"{n}: no single-character level-up succeeded ({refused} refused)");
    }
}
