using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>1.3.0-dev skills: reading and changing recorded skill and Expertise picks.</summary>
public class SkillProficiencyTests
{
    private const string LastLight = "/tmp/bg3-test-saves/bard-lastlight-late/bard-lastlight-late.lsv";
    private const string Nautiloid = "/tmp/sample-saves/nautiloid-0h08m.lsv";
    private static readonly string[] AllSaves =
    {
        LastLight, Nautiloid,
        "/tmp/bg3-test-saves/bard-post-p8.lsv",
        "/tmp/bg3-test-saves/tav-bv821/tav-bv821.lsv",
        "/tmp/bg3-test-saves/wyll-wild117/wyll-wild117.lsv",
        "/tmp/bg3-test-saves/rosymorn/rosymorn.lsv",
        "/tmp/bg3-test-saves/wyll-0h57.lsv",
        "/tmp/forest/forest-3h19m.lsv"
    };

    private static string Require(string path)
    {
        Assert.True(File.Exists(path), "Sample save missing: " + path);
        return path;
    }

    private static (TempDir Dir, string Copy) CopySave(string lsv, string name)
    {
        var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", name + "__Test");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, name + ".lsv");
        File.Copy(Require(lsv), copy);
        return (dir, copy);
    }

    private static PartyMember Named(LoadedSave save, string name) =>
        save.Characters.Single(c => c.DisplayName == name);

    private static string Picks(PartyMember member) =>
        string.Join(",", member.Skills!.Choices.Select(c => c.Key + "=" + SkillNames.Internal[c.Skill]));

    private static string Written(ExportResult result) => Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");

    private static NewAgeBlob Blob(string lsv) =>
        NewAgeBlob.FromGlobals(LsfDocument.Read(LspkPackage.Read(lsv).Require("Globals.lsf").Uncompressed));

    [Fact, Trait("Category", "Core")]
    public void Skill_numbers_follow_the_game_enum()
    {
        Assert.Equal(18, SkillNames.Count);
        Assert.Equal("Deception", SkillNames.Internal[0]);
        Assert.Equal("Athletics", SkillNames.Internal[12]);
        Assert.Equal("Survival", SkillNames.Internal[17]);
        Assert.Equal(18, SkillNames.SheetOrder.Distinct().Count());
        Assert.Equal(16, SkillNames.Parse("perception"));
        Assert.Equal(5, SkillNames.Parse("Sleight of Hand"));
        Assert.Throws<SaveFormatException>(() => SkillNames.Parse("Cooking"));
    }

    [Fact, Trait("Category", "Core")]
    public void Built_in_data_has_every_class_list_and_background()
    {
        Assert.Equal(18, SkillSources.ListSkills("f974ebd6-3725-4b90-bb5c-2b647d41615d")!.Count);
        Assert.Equal(new[] { 8, 14, 15, 3, 11 }.OrderBy(x => x), SkillSources.ListSkills("6cb9d731-a518-46f0-b20e-9e2bf18e6acd")!.OrderBy(x => x));
        Assert.Equal(new[] { "Insight", "Religion" }, SkillSources.Background("633aa4be-365f-4358-ba56-e2b85f9a88ec")!.Proficiency);
        Assert.Equal(new[] { "Medicine", "Intimidation" }, SkillSources.Background("20d865ea-03bd-47bf-97d3-777e1b36b073")!.Proficiency);
        Assert.Equal(new[] { "Arcana", "History" }, SkillSources.Background("8807a6c6-d8cf-494b-aec2-cc01d7517a56")!.Proficiency);
        Assert.Equal(new[] { "Perception", "Stealth" }, SkillSources.Race("a459ba68-a9ec-4c8e-b127-602615f5b4c0")!.Proficiency);
        Assert.Null(SkillSources.ListSkills("00000000-0000-0000-0000-000000000001"));
    }

    [Fact, Trait("Category", "Core")]
    public void Companion_picks_read_as_the_game_shows_them()
    {
        var save = new SaveService().Load(Require(LastLight));
        var shadowheart = Named(save, "Shadowheart");
        Assert.Equal("L1:P0:0=Medicine,L1:P0:1=Persuasion", Picks(shadowheart));
        Assert.Equal("Acolyte", shadowheart.Skills!.BackgroundName);
        Assert.True(shadowheart.Skills.Row(14).Proficient && shadowheart.Skills.Row(14).HasFixedSource);
        Assert.Equal("L1:P0:0=Stealth,L1:P0:1=Acrobatics,L1:P0:2=Persuasion,L1:P0:3=Performance,L1:E0:0=SleightOfHand,L1:E0:1=Stealth,L6:E0:0=Deception,L6:E0:1=Persuasion",
            Picks(Named(save, "Astarion")));
        Assert.Equal("Charlatan", Named(save, "Astarion").Skills!.BackgroundName);
        Assert.Equal("L1:P0:0=Survival,L1:P0:1=Acrobatics", Picks(Named(save, "Lae'zel")));
        var gale = Named(save, "Gale");
        Assert.Equal("L1:P0:0=Persuasion,L1:P1:0=Religion,L1:P1:1=Investigation", Picks(gale));
        Assert.Equal(1, gale.Skills!.Choices[0].SourceType);
        Assert.Equal("Sage", gale.Skills.BackgroundName);
        var bard = Named(save, "Bard");
        Assert.Equal("Wood Elf", bard.Skills!.RaceName);
        Assert.True(bard.Skills.Row(6).Proficient && bard.Skills.Row(16).Proficient);
        Assert.True(bard.Skills.Row(2).Expertise && bard.Skills.Row(3).Expertise);
    }

    [Fact, Trait("Category", "Core")]
    public void Every_test_save_reads_without_errors_and_both_copies_agree()
    {
        int characters = 0, picks = 0;
        foreach (var lsv in AllSaves)
        {
            var save = new SaveService().Load(Require(lsv));
            foreach (var member in save.Characters)
            {
                Assert.NotNull(member.Skills);
                var read = SkillProficiencyStore.Read(save.CharacterData!, member.EntityIndex);
                if (!read.Readable) continue;
                characters++;
                picks += read.Choices.Count;
                Assert.All(read.Choices, c => Assert.NotNull(SkillSources.ListSkills(c.ListId)));
                Assert.All(read.Choices, c => Assert.Contains(c.Skill, SkillSources.ListSkills(c.ListId)!));
            }
        }
        Assert.True(characters >= 20, "characters " + characters);
        Assert.True(picks >= 60, "picks " + picks);
    }

    [Fact, Trait("Category", "Core")]
    public void Check_refuses_wasted_off_list_and_orphaned_picks()
    {
        var save = new SaveService().Load(Require(LastLight));
        var shadowheart = Named(save, "Shadowheart").Skills!;
        Assert.True(SkillProficiencyService.Check(shadowheart, new[] { new SkillChange("L1:P0:0", 8) }).Ok);
        Assert.Contains("Acolyte background", SkillProficiencyService.Check(shadowheart, new[] { new SkillChange("L1:P0:0", 14) }).Errors.OnlyOne());
        Assert.Contains("not on the list", SkillProficiencyService.Check(shadowheart, new[] { new SkillChange("L1:P0:0", 6) }).Errors.OnlyOne());
        Assert.Contains("already one of", SkillProficiencyService.Check(shadowheart, new[] { new SkillChange("L1:P0:0", 3) }).Errors.OnlyOne());
        Assert.Equal(new[] { 8, 15 }, SkillProficiencyService.Options(shadowheart, "L1:P0:0").OrderBy(x => x));

        var bard = Named(save, "Bard").Skills!;
        var orphan = SkillProficiencyService.Check(bard, new[] { new SkillChange("L1:P0:1", 8) });
        Assert.Contains("Expertise", orphan.Errors.OnlyOne());
        Assert.True(SkillProficiencyService.Check(bard, new[] { new SkillChange("L1:P0:1", 8), new SkillChange("L3:E0:1", 1) }).Ok);
        Assert.Contains("not proficient", SkillProficiencyService.Check(bard, new[] { new SkillChange("L3:E0:0", 7) }).Errors.OnlyOne());
        var dupe = SkillProficiencyService.Check(bard, new[] { new SkillChange("L3:E0:0", 3) }).Errors;
        Assert.True(dupe.Count == 1 && dupe[0].Contains("another pick"), string.Join(" | ", dupe));
        Assert.Contains("twice", SkillProficiencyService.Check(bard, new[] { new SkillChange("L1:P0:0", 8), new SkillChange("L1:P0:0", 7) }).Errors.OnlyOne());
    }

    [Fact, Trait("Category", "Core")]
    public void Swap_to_a_skill_already_in_the_value_pool_changes_only_the_two_slots()
    {
        var (dir, copy) = CopySave(LastLight, "LastLight");
        using var _ = dir;
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var laezel = Named(loaded, "Lae'zel");
        var original = Blob(copy);
        int poolRows = original.Require(SkillProficiencyStore.ValueTable).RowCount;

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = laezel.EntityId, SkillChanges = { new SkillChange("L1:P0:0", 16) } } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));

        var after = service.Load(Written(result));
        Assert.Equal("L1:P0:0=Perception,L1:P0:1=Acrobatics", Picks(Named(after, "Lae'zel")));
        foreach (var other in loaded.Characters.Where(c => c.EntityId != laezel.EntityId))
            Assert.Equal(Picks(other), Picks(after.Characters.Single(c => c.EntityId == other.EntityId)));

        var written = Blob(Written(result));
        Assert.Equal(poolRows, written.Require(SkillProficiencyStore.ValueTable).RowCount);
        var a = original.WrittenBytes();
        var b = written.WrittenBytes();
        Assert.Equal(a.Length, b.Length);
        var slots = written.Require(SkillProficiencyStore.SlotTable);
        var diffs = Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).ToList();
        Assert.NotEmpty(diffs);
        // Only the checksum (header bytes 8-15) and two 8-byte SkillAddSlot rows may differ.
        var outside = diffs.Where(i => !(i >= 8 && i < 16) && !(i >= slots.Start && i < slots.Start + slots.RowCount * slots.RowLength)).ToList();
        Assert.True(outside.Count == 0, "bytes outside the slots changed: " + string.Join(",", outside.Take(20)));
        var rowsChanged = diffs.Where(i => i >= slots.Start).Select(i => (i - slots.Start) / slots.RowLength).Distinct().Count();
        Assert.Equal(2, rowsChanged);
    }

    [Fact, Trait("Category", "Core")]
    public void Swap_to_a_new_skill_grows_the_pool_and_round_trips_back()
    {
        var (dir, copy) = CopySave(LastLight, "LastLight");
        using var _ = dir;
        var service = new SaveService();
        var loaded = service.Load(copy);
        var shadowheart = Named(loaded, "Shadowheart");
        var pool = Blob(copy).Require(SkillProficiencyStore.ValueTable);
        Assert.DoesNotContain(Enumerable.Range(0, pool.RowCount), r => Blob(copy).ReadU64(SkillProficiencyStore.ValueTable, r, 0) == 8);

        var first = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = shadowheart.EntityId, SkillChanges = { new SkillChange("L1:P0:0", 8) } } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var edited = service.Load(Written(first));
        Assert.Equal("L1:P0:0=History,L1:P0:1=Persuasion", Picks(Named(edited, "Shadowheart")));
        Assert.Equal(pool.RowCount + 1, Blob(Written(first)).Require(SkillProficiencyStore.ValueTable).RowCount);
        Assert.True(Named(edited, "Shadowheart").Skills!.Row(8).Proficient);
        Assert.False(Named(edited, "Shadowheart").Skills!.Row(15).Proficient);
        foreach (var other in loaded.Characters.Where(c => c.EntityId != shadowheart.EntityId))
            Assert.Equal(Picks(other), Picks(edited.Characters.Single(c => c.EntityId == other.EntityId)));

        var back = service.Export(Written(first), new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = shadowheart.EntityId, SkillChanges = { new SkillChange("L1:P0:0", 15) } } }
        }, Path.Combine(dir.Path, "backups2"), Path.Combine(dir.Path, "story"));
        var restored = service.Load(Written(back));
        foreach (var c in loaded.Characters)
            Assert.Equal(Picks(c), Picks(restored.Characters.Single(x => x.EntityId == c.EntityId)));
    }

    [Fact, Trait("Category", "Core")]
    public void Expertise_swap_and_proficiency_swap_together()
    {
        var (dir, copy) = CopySave(LastLight, "LastLight");
        using var _ = dir;
        var service = new SaveService();
        var bard = Named(service.Load(copy), "Bard");
        var result = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = bard.EntityId, SkillChanges = { new SkillChange("L1:P0:1", 8), new SkillChange("L3:E0:1", 8) } } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var after = Named(service.Load(Written(result)), "Bard");
        Assert.Contains("L1:P0:1=History", Picks(after));
        Assert.Contains("L3:E0:1=History", Picks(after));
        Assert.True(after.Skills!.Row(8).Expertise);
        Assert.False(after.Skills.Row(3).Proficient);
    }

    [Fact, Trait("Category", "Core")]
    public void Skill_change_with_an_item_add_survives_the_full_repack()
    {
        var (dir, copy) = CopySave(LastLight, "LastLight");
        using var _ = dir;
        var service = new SaveService();
        var loaded = service.Load(copy);
        var shadowheart = Named(loaded, "Shadowheart");
        var astarion = Named(loaded, "Astarion");
        var result = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = shadowheart.EntityId,
                    SkillChanges = { new SkillChange("L1:P0:0", 8) },
                    AddedItems = new List<ItemAddition> { new() { Stats = "OBJ_Potion_Healing", DisplayName = "Potion of Healing", Amount = 2 } }
                },
                new CharacterEdit { EntityId = astarion.EntityId, SkillChanges = { new SkillChange("L6:E0:0", 2) } }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        Assert.Equal(1, result.ItemsAdded);
        var after = service.Load(Written(result));
        Assert.Equal("L1:P0:0=History,L1:P0:1=Persuasion", Picks(Named(after, "Shadowheart")));
        Assert.Contains("L6:E0:0=Performance", Picks(Named(after, "Astarion")));
        foreach (var other in loaded.Characters.Where(c => c.EntityId != shadowheart.EntityId && c.EntityId != astarion.EntityId))
            Assert.Equal(Picks(other), Picks(after.Characters.Single(c => c.EntityId == other.EntityId)));
        var blob = Blob(Written(result));
        blob.VerifyChecksum();
        blob.VerifyGameLayout();
    }

    [Fact, Trait("Category", "Core")]
    public void Small_pool_save_grows_and_repeat_edits_stay_readable()
    {
        var (dir, copy) = CopySave(Nautiloid, "Nautiloid");
        using var _ = dir;
        var service = new SaveService();
        var tav = service.Load(copy).Characters.Single(c => c.Skills!.Choices.Count > 0);
        Assert.Equal("Sage", tav.Skills!.BackgroundName);
        Assert.Equal("L1:P0:0=Intimidation,L1:P0:1=Insight", Picks(tav));
        string current = copy;
        int[][] steps = { new[] { 12, 15 }, new[] { 3, 11 }, new[] { 1, 14 } };
        int n = 0;
        foreach (var step in steps)
        {
            var result = service.Export(current, new SaveEditRequest
            {
                Characters = { new CharacterEdit { EntityId = tav.EntityId, SkillChanges = { new SkillChange("L1:P0:0", step[0]), new SkillChange("L1:P0:1", step[1]) } } }
            }, Path.Combine(dir.Path, "backups" + n++), Path.Combine(dir.Path, "story"));
            current = Written(result);
            var after = service.Load(current).Characters.Single(c => c.EntityId == tav.EntityId);
            Assert.Equal($"L1:P0:0={SkillNames.Internal[step[0]]},L1:P0:1={SkillNames.Internal[step[1]]}", Picks(after));
            Blob(current).VerifyChecksum();
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Refused_changes_write_nothing()
    {
        var (dir, copy) = CopySave(LastLight, "LastLight");
        using var _ = dir;
        var service = new SaveService();
        var shadowheart = Named(service.Load(copy), "Shadowheart");
        var story = Path.Combine(dir.Path, "story");
        int folders = Directory.GetDirectories(story).Length;
        foreach (var change in new[] { new SkillChange("L1:P0:0", 14), new SkillChange("L1:P0:0", 6), new SkillChange("L9:P0:0", 8) })
        {
            Assert.Throws<SaveFormatException>(() => service.Export(copy, new SaveEditRequest
            {
                Characters = { new CharacterEdit { EntityId = shadowheart.EntityId, SkillChanges = { change } } }
            }, Path.Combine(dir.Path, "backups"), story));
            Assert.Equal(folders, Directory.GetDirectories(story).Length);
        }
    }

}

internal static class SkillTestErrors
{
    public static string OnlyOne(this IReadOnlyList<string> errors)
    {
        Xunit.Assert.True(errors.Count == 1, "Expected one error, got: " + string.Join(" | ", errors));
        return errors[0];
    }
}
