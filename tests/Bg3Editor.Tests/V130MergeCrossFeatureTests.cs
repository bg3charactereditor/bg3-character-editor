using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.3 merge: background change, skill picks, racial traits and level-up choices written together in one
/// save, on different characters and on the same character, then read back. Also checks that the level-up
/// reader and the skill reader agree on every character's level-up records.
/// </summary>
public sealed class V130MergeCrossFeatureTests
{
    internal const string Forest = "/tmp/forest/forest-3h19m.lsv";
    internal const string Barbarian = "d8cadb42-0ff9-4049-afaf-e5d78d06a399";
    internal const string Berserker = "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef";
    private static readonly string[] AllSaves =
    {
        "/tmp/bg3-test-saves/bard-lastlight-late/bard-lastlight-late.lsv",
        "/tmp/bg3-test-saves/tav-bv821/tav-bv821.lsv",
        "/tmp/bg3-test-saves/wyll-wild117/wyll-wild117.lsv",
        "/tmp/bg3-test-saves/rosymorn/rosymorn.lsv",
        "/tmp/forest/forest-3h19m.lsv"
    };

    internal static string Require(string path)
    {
        Assert.True(File.Exists(path), "Sample save missing: " + path);
        return path;
    }

    internal static string CopySave(TempDir dir, string lsv, string name)
    {
        var folder = Path.Combine(dir.Path, "story", name + "__Test");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, name + ".lsv");
        File.Copy(Require(lsv), copy);
        return copy;
    }

    internal static PartyMember Named(LoadedSave save, string name) => save.Characters.Single(c => c.DisplayName == name);
    internal static string Written(ExportResult result) => Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
    internal static string Picks(PartyMember m) =>
        string.Join(",", (m.Skills?.Choices ?? new List<SkillChoice>()).OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Key + "=" + SkillNames.Name(c.Skill)));
    internal static string Pick(PartyMember m, string key) => SkillNames.Name(m.Skills!.Choices.Single(c => c.Key == key).Skill);
    internal static int Skill(string name) => SkillNames.Parse(name);
    internal static string BgId(string name) => BackgroundCatalog.Find(name)!.Id;
    internal static string TraitId(string name) => RacialTraitCatalog.FindPassive(name)!.Id;

    internal static void AssertValidPackage(string lsv)
    {
        var blob = NewAgeBlob.FromGlobals(LsfDocument.Read(LspkPackage.Read(lsv).Require("Globals.lsf").Uncompressed));
        blob.VerifyChecksum();
        blob.VerifyGameLayout();
    }

    [Fact, Trait("Category", "Core")]
    public void Four_features_on_four_characters_in_one_save()
    {
        using var dir = new TempDir();
        var copy = CopySave(dir, Forest, "Merge four");
        var originalHash = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var karlach = Named(loaded, "Karlach");
        var tav = Named(loaded, "Tav Test");
        var laezel = Named(loaded, "Lae'zel");
        var gale = Named(loaded, "Gale");
        Assert.Equal(1, karlach.Level);
        Assert.Equal("Sage", BackgroundCatalog.Find(tav.BackgroundId)!.Name);

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit { EntityId = karlach.EntityId, LevelUps = { new LevelUpPick { ClassId = Barbarian }, new LevelUpPick { ClassId = Barbarian, SubclassId = Berserker } } },
                new CharacterEdit { EntityId = tav.EntityId, NewBackground = "Acolyte", ConfirmBackgroundChange = true, SkillChanges = { new SkillChange("L1:P0:1", Skill("Persuasion")) } },
                new CharacterEdit { EntityId = laezel.EntityId, SkillChanges = { new SkillChange("L1:P0:0", Skill("History")) } },
                new CharacterEdit { EntityId = gale.EntityId, AddedPassives = { "Darkvision" }, ConfirmRacialTraits = true }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(originalHash, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.True(Directory.Exists(result.BackupFolder));
        Assert.NotEmpty(Directory.GetFiles(result.BackupFolder, "*", SearchOption.AllDirectories));
        var written = Written(result);
        AssertValidPackage(written);
        var after = service.Load(written);

        var k2 = Named(after, "Karlach");
        Assert.Equal(3, k2.Level);
        Assert.Equal(3, LevelUpRecords.Read(after.CharacterData!, k2.EntityIndex).Count);
        Assert.Equal(Picks(karlach), Picks(k2));
        Assert.Equal(karlach.BackgroundId, k2.BackgroundId);

        var t2 = Named(after, "Tav Test");
        Assert.Equal(BgId("Acolyte"), t2.BackgroundId, ignoreCase: true);
        Assert.Equal("Persuasion", Pick(t2, "L1:P0:1"));
        Assert.Equal("Intimidation", Pick(t2, "L1:P0:0"));
        Assert.Contains("Acolyte", t2.Skills!.BackgroundName);
        Assert.True(t2.Skills.Row(Skill("Insight")).Proficient); // from the new background
        Assert.True(t2.Skills.Row(Skill("Religion")).Proficient);

        var l2 = Named(after, "Lae'zel");
        Assert.Equal("History", Pick(l2, "L1:P0:0"));
        Assert.Equal(laezel.Level, l2.Level);

        var g2 = Named(after, "Gale");
        Assert.Contains(TraitId("Darkvision"), g2.ScriptPassives, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(Picks(gale), Picks(g2));

        foreach (var other in loaded.Characters.Where(c => c.DisplayName is not ("Karlach" or "Tav Test" or "Lae'zel" or "Gale")))
        {
            var now = after.Characters.Single(c => c.EntityId == other.EntityId);
            Assert.Equal(Picks(other), Picks(now));
            Assert.Equal(other.Level, now.Level);
            Assert.Equal(other.BackgroundId, now.BackgroundId);
            Assert.Equal(other.ScriptPassives.OrderBy(p => p), now.ScriptPassives.OrderBy(p => p));
        }
    }

    [Fact, Trait("Category", "Core")]
    public void All_four_features_on_the_same_character()
    {
        using var dir = new TempDir();
        var copy = CopySave(dir, Forest, "Merge same");
        var originalHash = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var karlach = Named(loaded, "Karlach");
        Assert.True(karlach.CanChangeBackground);

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = karlach.EntityId,
                    LevelUps = { new LevelUpPick { ClassId = Barbarian }, new LevelUpPick { ClassId = Barbarian, SubclassId = Berserker } },
                    NewBackground = "Sage", ConfirmBackgroundChange = true,
                    SkillChanges = { new SkillChange("L1:P0:0", Skill("Nature")) },
                    AddedPassives = { "Dwarven Resilience" }, ConfirmRacialTraits = true
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(originalHash, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.True(Directory.Exists(result.BackupFolder));
        var written = Written(result);
        AssertValidPackage(written);
        var after = service.Load(written);
        var k2 = Named(after, "Karlach");
        Assert.Equal(3, k2.Level);
        Assert.Equal(BgId("Sage"), k2.BackgroundId, ignoreCase: true);
        Assert.Equal("Nature", Pick(k2, "L1:P0:0"));
        Assert.Equal("Intimidation", Pick(k2, "L1:P0:1"));
        Assert.Contains(TraitId("Dwarven Resilience"), k2.ScriptPassives, StringComparer.OrdinalIgnoreCase);
        var levels = LevelUpRecords.Read(after.CharacterData!, k2.EntityIndex);
        Assert.Equal(3, levels.Count);
        Assert.Equal(Berserker, levels[2].SubclassId);
        Assert.Equal("", LevelUpWriter.ReadState(after.CharacterData!, k2.EntityIndex).Problem);
        // the skill reader still reads the level records the level-up writer added
        Assert.True(k2.Skills!.CanEdit);
        Assert.Equal(karlach.Skills!.Choices.Count, k2.Skills.Choices.Count);
    }

    [Fact, Trait("Category", "Core")]
    public void Skill_pick_is_checked_against_the_queued_background()
    {
        using var dir = new TempDir();
        var copy = CopySave(dir, Forest, "Merge refuse");
        var service = new SaveService();
        var tav = Named(service.Load(copy), "Tav Test");
        int storyBefore = Directory.GetDirectories(Path.Combine(dir.Path, "story")).Length;

        // Religion comes from the new Acolyte background, so a class pick on it would be wasted.
        var ex = Assert.Throws<SaveFormatException>(() => service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = tav.EntityId, NewBackground = "Acolyte", ConfirmBackgroundChange = true, SkillChanges = { new SkillChange("L1:P0:0", Skill("Religion")) } } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
        Assert.Contains("Religion", ex.Message);
        Assert.Contains("Acolyte", ex.Message);
        Assert.Equal(storyBefore, Directory.GetDirectories(Path.Combine(dir.Path, "story")).Length);

        // Without the background change the same pick is allowed (Sage does not give Religion).
        var ok = SkillProficiencyService.Check(tav.Skills!, new[] { new SkillChange("L1:P0:0", Skill("Religion")) });
        Assert.True(ok.Ok);

        // The queued sheet shows the new background's locked skills and names the wasted pick.
        var queued = SaveService.QueuedSkillSheet(tav, new CharacterEdit { EntityId = tav.EntityId, NewBackground = "Acolyte" })!;
        Assert.Contains("Acolyte", queued.BackgroundName);
        Assert.True(queued.Row(Skill("Religion")).HasFixedSource);
        Assert.False(queued.Row(Skill("Arcana")).Proficient); // Sage's Arcana is gone
        var notes = SaveService.BackgroundSkillNotes(tav, new CharacterEdit { EntityId = tav.EntityId, NewBackground = "Acolyte" });
        Assert.Contains(notes, n => n.Contains("Insight") && n.Contains("wasted"));
        var fixedNotes = SaveService.BackgroundSkillNotes(tav, new CharacterEdit { EntityId = tav.EntityId, NewBackground = "Acolyte", SkillChanges = { new SkillChange("L1:P0:1", Skill("Persuasion")) } });
        Assert.Empty(fixedNotes);

        // An unconfirmed background change lists the wasted pick in its warning.
        var unconfirmed = Assert.Throws<SaveFormatException>(() => service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = tav.EntityId, NewBackground = "Acolyte" } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
        Assert.Contains("wasted", unconfirmed.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void Level_up_reader_and_skill_reader_agree()
    {
        int compared = 0;
        foreach (var lsv in AllSaves)
        {
            var save = new SaveService().Load(Require(lsv));
            foreach (var member in save.Characters)
            {
                if (member.Skills == null || !member.Skills.CanEdit) continue;
                var levels = LevelUpRecords.Read(save.CharacterData!, member.EntityIndex);
                Assert.NotEmpty(levels);
                Assert.True(member.Skills.Choices.All(c => c.CharacterLevel >= 1 && c.CharacterLevel <= levels.Count), member.DisplayName + " in " + lsv);
                for (int i = 0; i < levels.Count; i++)
                {
                    int level = i + 1;
                    foreach (var (kind, readerKind) in new[] { (SkillChoiceKind.Proficiency, "Skill"), (SkillChoiceKind.Expertise, "Expertise") })
                    {
                        var fromSkills = member.Skills.Choices.Where(c => c.CharacterLevel == level && c.Kind == kind)
                            .Select(c => SkillNames.Name(c.Skill)).OrderBy(n => n).ToList();
                        var fromLevels = levels[i].Choices.Where(c => c.Kind == readerKind).SelectMany(c => c.Values)
                            .OrderBy(n => n).ToList();
                        Assert.True(fromSkills.SequenceEqual(fromLevels),
                            $"{member.DisplayName} level {level} {kind} in {lsv}: skills reader [{string.Join(", ", fromSkills)}] vs level-up reader [{string.Join(", ", fromLevels)}]");
                        compared++;
                    }
                }
            }
        }
        Assert.True(compared > 20);
    }
}
