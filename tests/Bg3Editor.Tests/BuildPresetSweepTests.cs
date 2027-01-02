using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// Release sweep: applies every build to a fresh level-1 sample character (one of the right class and level-1 subclass
/// where the Ref saves have one; otherwise the Base L1 Tav, which takes the conflict path), levels to 12 where the
/// editor can, adds and equips the Act 3 gear, saves, reads it back and checks every queued piece. Split in four so the
/// classes can run in parallel.
/// </summary>
public static class BuildPresetSweep
{
    private sealed record Sample(string File, string Name, string ClassId, string SubclassId);

    private static readonly Lazy<List<Sample>> Samples = new(() =>
    {
        var list = new List<Sample>();
        var dir = BuildPresetTests.RefDir();
        if (dir == null) return list;
        foreach (var f in Directory.GetFiles(dir, "Ref *1*.lsv").OrderBy(x => x.Contains("Base L1") ? 0 : 1).ThenBy(x => x, StringComparer.Ordinal))
        {
            var s = new SaveService().Load(f);
            foreach (var c in s.Characters)
            {
                var st = LevelUpWriter.ReadState(s.CharacterData!, c.EntityIndex);
                if (st.Problem.Length == 0 && st.Level == 1 && st.Classes.Count == 1)
                    list.Add(new Sample(f, c.DisplayName, st.Classes[0].ClassId, st.Classes[0].SubclassId));
            }
        }
        return list;
    });

    public static IEnumerable<object[]> Part(int part) =>
        BuildPresetCatalog.All.Select((b, i) => (b, i)).Where(x => x.i % 4 == part).Select(x => new object[] { x.b.Id });

    public static void Run(string id)
    {
        if (BuildPresetTests.RefDir() == null) return;
        var b = BuildPresetCatalog.Find(id)!;
        string E = LevelUpRecords.EmptyGuid;
        string wantSub = LevelUpRules.SubclassLevelFor(b.StartingClassId) == 1 && b.Subclasses.TryGetValue(b.StartingClass, out var s) ? s.Id : E;
        var exact = Samples.Value.FirstOrDefault(x => x.ClassId.Equals(b.StartingClassId, StringComparison.OrdinalIgnoreCase)
                         && (x.SubclassId == E || x.SubclassId.Equals(wantSub, StringComparison.OrdinalIgnoreCase)));
        var sample = exact
                     ?? Samples.Value.FirstOrDefault(x => x.File.Contains("Base L1") && x.Name == "throwaway campaign")
                     ?? Samples.Value.First();
        using var dir = new TempDir();
        // Some early sample saves refuse parts of the build, exactly as the editor does for any edit there: Equip it for me
        // (no worn-items record yet) and a background change (the story has no goals for that background yet). The build is
        // then applied without that part, and the report says so.
        var notes = new List<string>();
        bool equip = true, background = true;
        var dirs = new List<TempDir>();
        BuildPresetTests.Applied? applied = null;
        try
        {
            for (int attempt = 0; attempt < 3 && applied == null; attempt++)
            {
                var d = attempt == 0 ? dir : new TempDir();
                if (attempt > 0) dirs.Add(d);
                try { applied = BuildPresetTests.Apply(d, sample.File, sample.Name, b, equip: equip, background: background); }
                catch (SaveFormatException ex) when (equip && ex.Message.Contains("can't be used on this save yet"))
                { equip = false; notes.Add("equip refused on this early save; gear added to bags"); }
                catch (SaveFormatException ex) when (background && ex.Message.Contains("has no goals for the new background"))
                { background = false; notes.Add("background change refused on this early save"); }
            }
            Assert.NotNull(applied);
            var a = applied!;
            string equipNote = string.Join("; ", notes);
        BuildPresetTests.Verify(a, sample.Name);
        if (exact != null) Assert.Equal("", a.Plan.Conflict);
        else Assert.NotEqual("", a.Plan.Conflict);
        var report = Environment.GetEnvironmentVariable("BG3_BUILD_REPORT") ?? Path.Combine(Path.GetTempPath(), "build-presets-report");
        Directory.CreateDirectory(Path.Combine(report, "sweep"));
        File.WriteAllText(Path.Combine(report, "sweep", id + ".tsv"), string.Join("\t", id, Path.GetFileNameWithoutExtension(sample.File), sample.Name,
            a.Plan.Conflict.Length > 0 ? "conflict" : a.Plan.AppliesFully ? "full" : "partial", "levels+" + a.Plan.LevelUps.Count,
            "items " + a.Result.ItemsAdded + "/" + (a.Edit.AddedItems?.Count ?? 0), "equipped " + a.Result.ItemsEquipped,
            "skills " + a.Edit.SkillChanges.Count, equipNote, "bg " + (a.Edit.NewBackground ?? "-"), a.Plan.LeftForGame.FirstOrDefault() ?? a.Plan.Conflict) + Environment.NewLine);
        }
        finally { foreach (var d in dirs) d.Dispose(); }
    }
}

[Trait("Category", "Release")]
public sealed class BuildPresetSweepA { public static IEnumerable<object[]> Builds => BuildPresetSweep.Part(0); [Theory, MemberData(nameof(Builds))] public void Apply_build_to_a_fresh_level_1_sample_and_read_it_back(string id) => BuildPresetSweep.Run(id); }
[Trait("Category", "Release")]
public sealed class BuildPresetSweepB { public static IEnumerable<object[]> Builds => BuildPresetSweep.Part(1); [Theory, MemberData(nameof(Builds))] public void Apply_build_to_a_fresh_level_1_sample_and_read_it_back(string id) => BuildPresetSweep.Run(id); }
[Trait("Category", "Release")]
public sealed class BuildPresetSweepC { public static IEnumerable<object[]> Builds => BuildPresetSweep.Part(2); [Theory, MemberData(nameof(Builds))] public void Apply_build_to_a_fresh_level_1_sample_and_read_it_back(string id) => BuildPresetSweep.Run(id); }
[Trait("Category", "Release")]
public sealed class BuildPresetSweepD { public static IEnumerable<object[]> Builds => BuildPresetSweep.Part(3); [Theory, MemberData(nameof(Builds))] public void Apply_build_to_a_fresh_level_1_sample_and_read_it_back(string id) => BuildPresetSweep.Run(id); }
