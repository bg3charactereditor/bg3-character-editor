using System.Security.Cryptography;
using System.Text;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>1.3.0-dev level-up choices: levels taken in the editor must be stored exactly the way the game stores a finished level-up.</summary>
public sealed class LevelUpChoicesTests
{
    private const string Barbarian = "d8cadb42-0ff9-4049-afaf-e5d78d06a399";
    private const string Fighter = "721dfac3-92d4-41f5-b773-b7072a86232f";
    private const string Berserker = "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef";
    private const string GreatWeaponMaster = "c09815f7-282b-4ccf-bd89-a51caa1b550f";
    private const string AbilityImprovement = "d215b9ad-9753-4d74-8ff9-24bf1dce53d6";

    [Fact, Trait("Category", "Core")]
    public void Karlach_one_to_three_matches_the_games_own_level_up()
    {
        var src = Find("BG3_FOREST_SAVE", "/tmp/forest/forest-3h19m.lsv");
        var game = Find("BG3_FOREST_V2_SAVE", "/tmp/forest-v2b/forest-3h19m-v2.lsv", "/tmp/forest-v2/forest-3h19m-v2.lsv");
        if (src == null || game == null) return;
        using var dir = new LevelUpTempDir();
        var copy = CopyIntoStory(dir.Path, src);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var karlach = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal(1, karlach.Level);
        Assert.Equal(3, karlach.EntitledLevel);

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = karlach.EntityId, LevelUps = { new LevelUpPick { ClassId = Barbarian }, new LevelUpPick { ClassId = Barbarian, SubclassId = Berserker } } } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.True(Directory.Exists(result.BackupFolder));
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var edited = new SaveService().Load(written);
        var again = edited.Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal(3, again.Level);
        var reference = new SaveService().Load(game);
        var real = reference.Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal(3, real.Level);

        var mine = LevelUpRecords.Read(edited.CharacterData!, again.EntityIndex);
        var theirs = LevelUpRecords.Read(reference.CharacterData!, real.EntityIndex);
        Assert.Equal(Summaries(theirs), Summaries(mine));
        Assert.Equal(Berserker, mine[2].SubclassId);
        Assert.False(mine[1].HasSelectors);
        Assert.False(mine[2].HasSelectors);

        Assert.Equal(
            LevelUpRecords.ReadClasses(reference.CharacterData!, real.EntityIndex).Select(c => (c.ClassId, c.SubclassId, c.Level)),
            LevelUpRecords.ReadClasses(edited.CharacterData!, again.EntityIndex).Select(c => (c.ClassId, c.SubclassId, c.Level)));

        foreach (var table in new[] { LevelUpRecords.ProgressionTable, LevelUpRecords.CreationTable })
        {
            var a = LevelUpRecords.RecordPointers(edited.CharacterData!, table, again.EntityIndex);
            var b = LevelUpRecords.RecordPointers(reference.CharacterData!, table, real.EntityIndex);
            Assert.Equal(3, a.Count);
            Assert.Equal(b.Count, a.Count);
            for (int i = 0; i < a.Count; i++)
            {
                var rowA = edited.CharacterData!.ReadData(a[i], LevelUpRecords.DataRowLength).ToArray();
                var rowB = reference.CharacterData!.ReadData(b[i], LevelUpRecords.DataRowLength).ToArray();
                Assert.Equal(rowB.AsSpan(0, 64).ToArray(), rowA.AsSpan(0, 64).ToArray());
                Assert.Equal(rowB.AsSpan(80, 16).ToArray(), rowA.AsSpan(80, 16).ToArray());
            }
        }
        Assert.Equal("", LevelUpWriter.ReadState(edited.CharacterData!, again.EntityIndex).Problem);

        var package = LspkPackage.Read(written);
        string info = Encoding.UTF8.GetString(package.Require("SaveInfo.json").Uncompressed);
        Assert.Contains("BerserkerPath", info);

        var blob = NewAgeBlob.FromGlobals(LsfDocument.Read(package.Require("Globals.lsf").Uncompressed));
        blob.VerifyChecksum();
        blob.VerifyGameLayout();
    }

    [Fact, Trait("Category", "Core")]
    public void Karlach_can_go_to_four_with_a_feat_and_the_edited_save_edits_again()
    {
        var src = Find("BG3_FOREST_SAVE", "/tmp/forest/forest-3h19m.lsv");
        if (src == null) return;
        using var dir = new LevelUpTempDir();
        var copy = CopyIntoStory(dir.Path, src);
        var karlach = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Karlach");
        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = karlach.EntityId, Level = 4,
                    LevelUps =
                    {
                        new LevelUpPick { ClassId = Barbarian },
                        new LevelUpPick { ClassId = Barbarian, SubclassId = Berserker },
                        new LevelUpPick { ClassId = Barbarian, FeatId = GreatWeaponMaster }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var edited = new SaveService().Load(written);
        var again = edited.Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal(4, again.Level);
        var history = LevelUpRecords.Read(edited.CharacterData!, again.EntityIndex);
        Assert.Equal(4, history.Count);
        Assert.Equal(GreatWeaponMaster, history[3].FeatId);
        Assert.Contains(again.Feats, f => f.Name == "Great Weapon Master" && f.CharacterLevel == 4);

        // The edited save can be edited again (a plain change on another field).
        var second = new SaveService().Export(written, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = again.EntityId, Experience = again.Experience + 1 } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var written2 = Path.Combine(second.NewSaveFolder, second.NewSaveName + ".lsv");
        var third = new SaveService().Load(written2);
        var k3 = third.Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal(4, k3.Level);
        Assert.Equal(4, LevelUpRecords.Read(third.CharacterData!, k3.EntityIndex).Count);
    }

    [Fact, Trait("Category", "Core")]
    public void Unsafe_level_ups_are_refused_in_plain_english()
    {
        var src = Find("BG3_FOREST_SAVE", "/tmp/forest/forest-3h19m.lsv");
        if (src == null) return;
        using var dir = new LevelUpTempDir();
        var copy = CopyIntoStory(dir.Path, src);
        var karlach = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Karlach");

        string Refused(int? level, params LevelUpPick[] picks)
        {
            var edit = new CharacterEdit { EntityId = karlach.EntityId, Level = level };
            edit.LevelUps.AddRange(picks);
            return Assert.Throws<SaveFormatException>(() => new SaveService().Export(copy, new SaveEditRequest { Characters = { edit } },
                Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"))).Message;
        }

        Assert.Contains("subclass", Refused(null, new LevelUpPick { ClassId = Barbarian }, new LevelUpPick { ClassId = Barbarian }));
        Assert.Contains("can only be levelled to 3", Refused(null, new LevelUpPick { ClassId = Barbarian }, new LevelUpPick { ClassId = Barbarian, SubclassId = Berserker }, new LevelUpPick { ClassId = Barbarian, FeatId = GreatWeaponMaster }));
        Assert.Contains("does not give a feat", Refused(null, new LevelUpPick { ClassId = Barbarian, FeatId = GreatWeaponMaster }));
        Assert.Contains("does not pick a subclass", Refused(null, new LevelUpPick { ClassId = Barbarian, SubclassId = Berserker }));
        Assert.Contains("fighting style", Refused(null, new LevelUpPick { ClassId = Fighter }));               // round 2: Fighter as a new class needs its fighting style
        Assert.Contains("skill", Refused(null, new LevelUpPick { ClassId = LevelUpRules.ResolveClass("Bard") }));   // unlocked picks: Bard as a new class is written now, but only with its skill, spell and instrument picks
        Assert.Contains("subclass", Refused(null, new LevelUpPick { ClassId = LevelUpRules.ResolveClass("Cleric") }));   // unlocked picks: Cleric as a new class needs its domain on the same level
        Assert.Contains("cantrip", Refused(null, new LevelUpPick { ClassId = "a865965f-501b-46e9-9eaa-7748e8c04d09" }));   // Wizard as a new class is written now, but only with its cantrips and spells
        // Levels to 12: Ability Improvement is written now, but only with its two ability picks.
        Assert.Contains("abilit", Refused(4, new LevelUpPick { ClassId = Barbarian }, new LevelUpPick { ClassId = Barbarian, SubclassId = Berserker }, new LevelUpPick { ClassId = Barbarian, FeatId = AbilityImprovement }));
        Assert.Contains("listed feats", Refused(4, new LevelUpPick { ClassId = Barbarian }, new LevelUpPick { ClassId = Barbarian, SubclassId = Berserker }, new LevelUpPick { ClassId = Barbarian }));
        Assert.False(Directory.Exists(Path.Combine(dir.Path, "story", "Tav__forest-3h19m - Edited 1")) && Directory.GetFiles(Path.Combine(dir.Path, "story"), "*.lsv", SearchOption.AllDirectories).Length > 1);
    }

    [Fact, Trait("Category", "Core")]
    public void Spellcaster_levels_are_left_to_the_game()
    {
        var honour = Find(null, TestData.P("release-v1.2.0-work/stress/infolders/honour/honour.lsv"),
            TestData.P("testing-tools-v1.2.0/test-saves/stress-samples/infolders/honour/honour.lsv"));
        if (honour == null) return;
        var loaded = new SaveService().Load(honour);
        foreach (var name in new[] { "Gale", "Wyll" })
        {
            var member = loaded.Characters.Single(c => c.DisplayName == name);
            var state = LevelUpWriter.ReadState(loaded.CharacterData!, member.EntityIndex);
            Assert.Equal("", state.Problem);
            var step = LevelUpWriter.NextStep(state, new List<LevelUpPick>(), state.Classes[0].ClassId, null);
            if (name == "Gale" && step.ClassLevel == 2)
            {
                // Round 2: Wizard 2 is written when Evocation School and its two spells are picked (checked against Ref 2 -> Ref 3).
                Assert.True(step.Writable);
                // Unlocked picks: all 9 schools are offered, Bladesinging too (its weapon pick, Ref Wizard Bladesinging 2).
                Assert.Contains(Evocation, step.SubclassChoices.Select(s => s.Id));
                Assert.Equal(9, step.SubclassChoices.Count);
                Assert.Contains(step.SubclassChoices, s => s.InternalName == "BladesingingSchool");
                Assert.Equal(2, step.ChoiceFor(Evocation)!.Count);
                continue;
            }
            if (name == "Gale")
            {
                // Levels to 12: Wizard 3-12 (Evocation) are written too, from the Ref Wizard chain.
                Assert.True(step.Writable, step.Reason);
                continue;
            }
            // All classes: Warlock levels (invocations, Pact Boon, spells with two swaps) now come from the game's
            // level-up table, checked against level records the game wrote.
            Assert.True(step.Writable, step.Reason);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Level_history_reads_on_every_sample_without_problems()
    {
        foreach (var path in new[]
        {
            Find("BG3_FOREST_SAVE", "/tmp/forest/forest-3h19m.lsv"),
            Find(null, "/tmp/bg3-test-saves/rosymorn/rosymorn.lsv", TestData.P("testing-tools-v1.2.0/test-saves/stress-samples/infolders/rosymorn/rosymorn.lsv")),
            Find(null, TestData.P("release-v1.2.0-work/stress/infolders/honour/honour.lsv"), TestData.P("testing-tools-v1.2.0/test-saves/stress-samples/infolders/honour/honour.lsv"))
        })
        {
            if (path == null) continue;
            var loaded = new SaveService().Load(path);
            foreach (var member in loaded.Characters.Where(c => c.InParty))
            {
                var state = LevelUpWriter.ReadState(loaded.CharacterData!, member.EntityIndex);
                Assert.True(state.Problem.Length == 0, member.DisplayName + ": " + state.Problem);
                Assert.Equal(member.Level, state.History.Count);
                Assert.All(state.History, h => Assert.False(string.IsNullOrWhiteSpace(LevelUpRecords.Describe(h, null))));
            }
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Command_line_picks_resolve_names()
    {
        var pick = LevelUpRules.ParsePick("Barbarian:Berserker", null);
        Assert.Equal(Barbarian, pick.ClassId);
        Assert.Equal(Berserker, pick.SubclassId);
        var feat = LevelUpRules.ParsePick("Barbarian::Great Weapon Master", null);
        Assert.Equal(GreatWeaponMaster, feat.FeatId);
        Assert.Null(feat.SubclassId);
        Assert.ThrowsAny<Exception>(() => LevelUpRules.ParsePick("Necromancer", null));
    }

    // Round 2: reference saves (Lolth-Sworn Drow Wizard). Ref 2 = before level 2, Ref 3 = after the game's Wizard 2
    // level-up (Evocation School, Burning Hands + Chromatic Orb), Ref 4 = after the game's Fighter 1 multiclass level (Duelling).
    private const string Wizard = "a865965f-501b-46e9-9eaa-7748e8c04d09";
    private const string Evocation = "c059dca1-c17d-4dce-8260-83ede5070eac";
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

    private static (List<string> Mine, List<string> Theirs, string Info) RebuildFromReference(int from, int to, int? level, params string[] picks)
    {
        var src = RefSave(from);
        var game = RefSave(to);
        Assert.True(src != null && game != null, "reference saves missing");
        using var dir = new LevelUpTempDir();
        var copy = CopyIntoStory(dir.Path, src!);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var member = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == RefCharacter);
        var edit = new CharacterEdit { EntityId = member.EntityId, Level = level };
        foreach (var pick in picks) edit.LevelUps.Add(LevelUpRules.ParsePick(pick, null));
        var result = new SaveService().Export(copy, new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var edited = new SaveService().Load(written);
        var again = edited.Characters.Single(c => c.DisplayName == RefCharacter);
        var reference = new SaveService().Load(game!);
        var real = reference.Characters.Single(c => c.DisplayName == RefCharacter);
        Assert.Equal(real.Level, again.Level);
        Assert.Equal("", LevelUpWriter.ReadState(edited.CharacterData!, again.EntityIndex).Problem);
        Assert.Equal(Summaries(LevelUpRecords.Read(reference.CharacterData!, real.EntityIndex)), Summaries(LevelUpRecords.Read(edited.CharacterData!, again.EntityIndex)));

        var package = LspkPackage.Read(written);
        string info = Encoding.UTF8.GetString(package.Require("SaveInfo.json").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(LsfDocument.Read(package.Require("Globals.lsf").Uncompressed));
        blob.VerifyChecksum();
        blob.VerifyGameLayout();
        return (LevelUpCanonical.Lines(edited.CharacterData!, again.EntityIndex).ToList(),
                LevelUpCanonical.Lines(reference.CharacterData!, real.EntityIndex).ToList(), info);
    }

    [Fact, Trait("Category", "Core")]
    public void Wizard_two_with_Evocation_and_two_spells_matches_the_games_own_level_up()
    {
        if (RefSave(2) == null || RefSave(3) == null) return;
        var (mine, theirs, info) = RebuildFromReference(2, 3, null, "Wizard:Evocation::Burning Hands+Chromatic Orb");
        // The only difference allowed: the game keeps the spells prepared on its level-up screen (5 here) on the newest
        // progression record and clears them at the next level-up; the editor leaves that list empty (spells are prepared in game).
        Assert.Single(theirs, l => l.Contains("tail=list05"));
        Assert.DoesNotContain(mine, l => l.Contains("tail=list"));
        Assert.Equal(theirs.Select(l => l.Replace("tail=list05", "tail=FF")), mine);
        Assert.Contains("EvocationSchool", info);
        Assert.Contains("\"Level\": 2", info.Replace("\"Level\":2", "\"Level\": 2"));
    }

    [Fact, Trait("Category", "Core")]
    public void Fighter_one_as_a_new_class_with_Duelling_matches_the_games_own_level_up()
    {
        if (RefSave(3) == null || RefSave(4) == null) return;
        var (mine, theirs, info) = RebuildFromReference(3, 4, 3, "Fighter:::Duelling");
        Assert.Equal(theirs, mine);
        Assert.Contains("Fighter", info);
        Assert.Contains("EvocationSchool", info);
    }

    [Fact, Trait("Category", "Core")]
    public void Spell_and_fighting_style_picks_are_checked()
    {
        var src = RefSave(2);
        var src3 = RefSave(3);
        if (src == null || src3 == null) return;
        void Refused(string save, int? level, params string[] picks)
        {
            using var dir = new LevelUpTempDir();
            var copy = CopyIntoStory(dir.Path, save);
            var member = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == RefCharacter);
            var edit = new CharacterEdit { EntityId = member.EntityId, Level = level };
            foreach (var pick in picks) edit.LevelUps.Add(LevelUpRules.ParsePick(pick, null));
            Assert.ThrowsAny<Exception>(() => new SaveService().Export(copy, new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
            Assert.Single(Directory.GetDirectories(Path.Combine(dir.Path, "story")));
        }
        Refused(src, null, "Wizard:Evocation::Burning Hands");                       // one spell instead of two
        Refused(src, null, "Wizard:Evocation::Burning Hands+Burning Hands");         // the same spell twice
        Refused(src, null, "Wizard:Evocation::Burning Hands+Mage Armor");            // already known from level 1
        Refused(src, null, "Wizard:Evocation");                                      // no spells picked
        Refused(src, null, "Wizard:Abjuration");                                     // not checked against a game save yet
        Assert.ThrowsAny<Exception>(() => LevelUpRules.ParsePick("Wizard:Berserker::Burning Hands+Chromatic Orb", null)); // not a Wizard subclass
        Refused(src3, 4, "Fighter:::Duelling", "Fighter:::Archery");                 // a style on Fighter 2, which has no picks (Fighter 2 right after starting is allowed now)
        Refused(src3, 3, "Fighter");                                                 // no fighting style
        Refused(src3, 3, "Fighter:::Duelling+Archery");                              // two fighting styles
        Refused(src, null, "Wizard:Evocation::Burning Hands+Fireball");                  // Fireball is not on the Wizard level 1 list (names of any level now resolve)
        Assert.ThrowsAny<Exception>(() => LevelUpRules.ParsePick("Barbarian:::Duelling", null));
    }

    [Fact, Trait("Category", "Core")]
    public void Command_line_spell_and_fighting_style_names_resolve()
    {
        var wizard = LevelUpRules.ParsePick("Wizard:Evocation::Burning Hands+chromatic orb", null);
        Assert.Equal(Wizard, wizard.ClassId);
        Assert.Equal(Evocation, wizard.SubclassId);
        Assert.Equal(new[] { "Zone_BurningHands", "Projectile_ChromaticOrb" }, wizard.Choices);
        var fighter = LevelUpRules.ParsePick("Fighter:::Duelling", null);
        Assert.Equal(Fighter, fighter.ClassId);
        Assert.Equal(new[] { "FightingStyle_Dueling" }, fighter.Choices);
        Assert.Equal(new[] { "FightingStyle_Defense" }, LevelUpRules.ParsePick("Fighter:::Defence", null).Choices);
    }

    private static IEnumerable<string> Summaries(List<LevelUpRecords.LevelEntry> entries) =>
        entries.Select(e => $"{e.CharacterLevel}|{e.ClassId}|{e.ClassLevel}|{e.SubclassId}|{e.FeatId}|" + string.Join(";", e.Choices.Select(c => c.Kind + "=" + string.Join(",", c.Values))));

    private static string? Find(string? env, params string[] candidates)
    {
        if (env != null)
        {
            var value = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrWhiteSpace(value) && File.Exists(value)) return value;
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string CopyIntoStory(string root, string src)
    {
        var folder = Path.Combine(root, "story", "Tav__" + Path.GetFileNameWithoutExtension(src));
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, Path.GetFileName(src));
        File.Copy(src, copy);
        return copy;
    }

    private sealed class LevelUpTempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bg3-levelup-" + Guid.NewGuid().ToString("N"));
        public LevelUpTempDir() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
    }
}
