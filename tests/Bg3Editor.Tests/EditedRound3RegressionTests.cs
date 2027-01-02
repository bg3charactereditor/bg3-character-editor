using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// 2027-01-01 in-game findings on the Fighter 5 multiclass saves:
/// 1. Fighter 5 -> Paladin (Devotion) -> Bard with a lute hung the game at 75% of LoadLevel. The Bard level's new
///    EquipmentSelector table was created in that save, and its begin/end pair was not a registered array-bound site,
///    so packing moved the rows without moving the character-creation copy's range (the progression copy read fine).
/// 2. Rogue 6 Expertise on a Fighter 5 / Rogue 6 showed single proficiency in the game. The cause was SelectorMeta
///    byte 44: the game sets it on every level of a class other than the first (game-made Ref Multi Rogue 6), the
///    editor only on the level that started the class. Round 3's limit to background or level 1 skills is removed.
/// </summary>
[Trait("Category", "Core")]
public class EditedRound3RegressionTests
{
    private const string Fighter5 = "Ref Fighter 5 - After";

    private static (string Written, string Tmp) Edit(string source, int level, params string[] picks)
    {
        var dir = LevelRefRegressionTests.Dir()!;
        var tmp = Path.Combine(Path.GetTempPath(), "bg3-round3-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(tmp, "story", "Tav__" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "save.lsv");
        File.Copy(Path.Combine(dir, source + ".lsv"), copy);
        var loaded = new SaveService().Load(copy);
        var member = loaded.Characters.Single(c => c.DisplayName == "Tav");
        var edit = new CharacterEdit { EntityId = member.EntityId, Level = level };
        foreach (var p in picks) edit.LevelUps.Add(LevelUpRules.ParsePick(p, null));
        var result = new SaveService().Export(copy, new SaveEditRequest { Characters = { edit } }, Path.Combine(tmp, "backups"), Path.Combine(tmp, "story"));
        return (Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"), tmp);
    }

    private static List<string> Canon(string save)
    {
        var loaded = new SaveService().Load(save);
        var tav = loaded.Characters.Single(c => c.DisplayName == "Tav");
        return LevelUpCanonical.Lines(loaded.CharacterData!, tav.EntityIndex);
    }

    private static string Body(string line) => System.Text.RegularExpressions.Regex.Replace(line[(line.IndexOf(' ') + 1)..], @" tail=\S+", "");

    [Fact]
    public void Bard_lute_level_keeps_both_record_copies_whole()
    {
        if (LevelRefRegressionTests.Dir() == null) return;
        var (written, tmp) = Edit(Fighter5, 7, "Paladin:Oath of Devotion",
            "Bard:::History+Target_ViciousMockery+Target_MageHand+Target_HealingWord+Target_Sleep+Target_Heroism+Target_CharmPerson+ARM_Instrument_Lute");
        try
        {
            var canon = Canon(written);
            Assert.DoesNotContain(canon, l => l.Contains("=bad"));
            var prog = canon.Single(l => l.StartsWith("prog L7 "));
            var cc = canon.Single(l => l.StartsWith("cc L7 "));
            Assert.Contains("s6=[", prog);
            Assert.DoesNotContain("s6=[]", prog);
            Assert.Equal(Body(prog), Body(cc));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    [Fact]
    public void The_save_that_hung_the_game_is_caught_by_the_record_check()
    {
        var dir = LevelRefRegressionTests.Dir();
        if (dir == null) return;
        var old = Path.Combine(dir, "..", "..", "ingame-picks", "edited-unlocked", "story");
        if (!Directory.Exists(old)) return;
        var hung = Directory.GetFiles(old, "Ref Fighter 5 - After - Edited 1.lsv", SearchOption.AllDirectories).FirstOrDefault();
        if (hung == null) return;
        Assert.Contains(Canon(hung), l => l.StartsWith("cc L7 ") && l.Contains("=bad"));
    }

    [Fact]
    public void Rogue_6_expertise_matches_the_game_made_level()
    {
        // Ref Multi Rogue 6: Fighter 5 / Rogue 5, then Rogue 6 with Expertise Religion and Insight on the game's
        // level-up screen. The editor's Rogue 6 must be the same record, including SelectorMeta byte 44 = 1.
        var dir = LevelRefRegressionTests.Dir();
        if (dir == null || !File.Exists(Path.Combine(dir, "Ref Multi Rogue 6 - After.lsv"))) return;
        var (written, tmp) = Edit("Ref Multi Rogue 6 - Before", 11, "Rogue:::Religion+Insight");
        try
        {
            var game = Canon(Path.Combine(dir, "Ref Multi Rogue 6 - After.lsv")).Select(Norm).ToList();
            var ours = Canon(written).Select(Norm).ToList();
            Assert.Equal(game, ours);
            Assert.Contains(ours, l => l.StartsWith("prog L11 ") && l.Contains("lvl=6 mc=1"));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    private static string Norm(string line) => System.Text.RegularExpressions.Regex.Replace(line, @" tail=\S+", " tail=FF");

    [Fact]
    public void Rogue_6_expertise_goes_on_any_proficient_skill_with_the_second_class_marker()
    {
        if (LevelRefRegressionTests.Dir() == null) return;
        string[] first = { "Rogue:::Sleight of Hand+Athletics+Intimidation", "Rogue", "Rogue:Thief", "Rogue::Ability Improvement::Dex+Dex", "Rogue" };
        // In game (2027-01-01, with byte 44 fixed): background Insight and Religion, racial Perception and Sleight of Hand
        // picked at Rogue 1 in the same edit all showed as Expertise after Rogue 6.
        foreach (var pair in new[] { "Insight+Religion", "Sleight of Hand+Perception" })
        {
            var (written, tmp) = Edit(Fighter5, 11, first.Append("Rogue:::" + pair).ToArray());
            try
            {
                var loaded = new SaveService().Load(written);
                var tav = loaded.Characters.Single(c => c.DisplayName == "Tav");
                var state = LevelUpWriter.ReadState(loaded.CharacterData!, tav.EntityIndex);
                Assert.Equal("", state.Problem);
                foreach (var s in pair.Split('+').Concat(new[] { "Athletics", "Intimidation" })) Assert.Contains(s, state.Expert!);
                var canon = Canon(written);
                Assert.DoesNotContain(canon, l => l.Contains("=bad"));
                // Every Rogue selector (class-owned, second class) stores 1; Fighter's and the feat's store 0.
                foreach (var l in canon.Where(l => l.StartsWith("prog L6 ") || l.StartsWith("prog L11 ")))
                    Assert.Matches(@"type=3 \S+ lvl=\d+ mc=1", l);
                Assert.DoesNotContain(canon, l => l.StartsWith("prog L9 ") && l.Contains("mc=1"));
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }
}
