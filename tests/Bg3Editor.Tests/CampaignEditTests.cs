using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class CampaignEditTests
{
    [Fact, Trait("Category", "Core")]
    public void Forest_save_reads_approval_inspiration_gold_and_balanced_rules()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        var loaded = new SaveService().Load(lsv);
        Assert.Equal(1, loaded.Inspiration);
        Assert.Equal(0, loaded.Tadpoles);
        Assert.Equal("DifficultyMedium", loaded.Campaign.DifficultyLabel);
        Assert.Equal("RulesetLarian", loaded.Campaign.RulesetLabel);
        Assert.False(loaded.Campaign.HonourRuleset);
        Assert.True(loaded.Campaign.CanEditRuleset);
        Assert.False(loaded.Campaign.HasCustomValues);
        Assert.Contains(loaded.Characters, c => c.CanEditApproval && c.Approval.HasValue);
        Assert.True(loaded.PartyGold >= 0);
        Assert.All(loaded.Characters, c => Assert.True(c.CanEditGold));
    }

    [Fact, Trait("Category", "Core")]
    public void Honour_save_reads_the_honour_ruleset()
    {
        string? lsv = Existing("/tmp/saves/honour.lsv");
        if (lsv == null) return;

        var loaded = new SaveService().Load(lsv);
        Assert.Equal("DifficultyHard", loaded.Campaign.DifficultyLabel);
        Assert.Equal("RulesetHonour", loaded.Campaign.RulesetLabel);
        Assert.True(loaded.Campaign.HonourRuleset);
        Assert.Equal(CampaignRules.DifficultyHard, loaded.Campaign.RulesetIds[0]);
        Assert.Equal(CampaignRules.RulesetHonour, loaded.Campaign.RulesetIds[1]);
        Assert.False(string.IsNullOrWhiteSpace(loaded.Campaign.GameSessionId));
    }

    [Fact, Trait("Category", "Core")]
    public void Approval_gold_inspiration_and_tadpoles_round_trip_on_the_forest_save()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));

        var service = new SaveService();
        var loaded = service.Load(copy);
        var hero = loaded.Characters.First(c => c.InParty);
        var companion = loaded.Characters.First(c => c.CanEditApproval);
        int approval = companion.Approval == 40 ? 41 : 40;
        int gold = hero.Gold + 75;

        var result = service.Export(copy, new SaveEditRequest
        {
            Inspiration = 3,
            Tadpoles = 2,
            Characters =
            {
                new CharacterEdit { EntityId = hero.EntityId, Gold = gold },
                new CharacterEdit { EntityId = companion.EntityId, Approval = approval }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var edited = service.Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        Assert.Equal(3, edited.Inspiration);
        Assert.Equal(2, edited.Tadpoles);
        Assert.Equal(gold, edited.Characters.First(c => c.EntityId == hero.EntityId).Gold);
        Assert.Equal(approval, edited.Characters.First(c => c.EntityId == companion.EntityId).Approval);
        Assert.Equal(loaded.PartyGold - hero.Gold + gold, edited.PartyGold);
    }

    [Fact, Trait("Category", "Core")]
    public void Fresh_save_can_gain_gold_inspiration_and_tadpoles()
    {
        string? lsv = Existing("/tmp/shield-compare/fresh/fresh-original.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Wyll__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));

        var service = new SaveService();
        var loaded = service.Load(copy);
        Assert.Equal(0, loaded.Inspiration);
        Assert.Equal(0, loaded.Tadpoles);
        var hero = loaded.Characters.First(c => c.InParty);
        Assert.Equal(0, hero.Gold);

        bool previous = ItemLibrary.ForceLibrary;
        ItemLibrary.ForceLibrary = true;
        try
        {
            var result = service.Export(copy, new SaveEditRequest
            {
                Inspiration = 2,
                Tadpoles = 1,
                Characters = { new CharacterEdit { EntityId = hero.EntityId, Gold = 250 } }
            }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

            Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
            var edited = service.Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
            Assert.Equal(2, edited.Inspiration);
            Assert.Equal(1, edited.Tadpoles);
            Assert.Equal(250, edited.Characters.First(c => c.EntityId == hero.EntityId).Gold);
            Assert.Equal(250, edited.PartyGold);
        }
        finally
        {
            ItemLibrary.ForceLibrary = previous;
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Inspiration_above_four_is_refused()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest.lsv");
        File.Copy(lsv, copy);

        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Export(copy, new SaveEditRequest
        {
            Inspiration = 5
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
        Assert.Contains("0 and 4", error.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void Honour_ruleset_can_be_turned_on_and_off()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();

        var on = service.Export(copy, new SaveEditRequest { HonourRuleset = true }, Path.Combine(dir.Path, "backups-on"), Path.Combine(dir.Path, "story"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var honour = service.Load(Path.Combine(on.NewSaveFolder, on.NewSaveName + ".lsv"));
        Assert.True(honour.Campaign.HonourRuleset);
        Assert.Equal("RulesetHonour", honour.Campaign.RulesetLabel);
        Assert.Equal("DifficultyMedium", honour.Campaign.DifficultyLabel);
        Assert.Equal(CampaignRules.RulesetHonour, honour.Campaign.RulesetIds[1]);

        var off = service.Export(Path.Combine(on.NewSaveFolder, on.NewSaveName + ".lsv"), new SaveEditRequest
        {
            HonourRuleset = false,
            Difficulty = "Tactician"
        }, Path.Combine(dir.Path, "backups-off"), Path.Combine(dir.Path, "story"));
        var restored = service.Load(Path.Combine(off.NewSaveFolder, off.NewSaveName + ".lsv"));
        Assert.False(restored.Campaign.HonourRuleset);
        Assert.Equal("RulesetLarian", restored.Campaign.RulesetLabel);
        Assert.Equal("DifficultyHard", restored.Campaign.DifficultyLabel);
        Assert.Equal(CampaignRules.DifficultyHard, restored.Campaign.RulesetIds[0]);
    }

    [Fact, Trait("Category", "Core")]
    public void Explorer_difficulty_is_refused_because_no_inspected_save_stored_it()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest.lsv");
        File.Copy(lsv, copy);

        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Export(copy, new SaveEditRequest
        {
            Difficulty = "Explorer"
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
        Assert.Contains("Explorer", error.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void Honour_profile_restore_refuses_a_file_that_is_not_a_failed_honour_profile()
    {
        string? lsv = Existing("/tmp/saves/honour.lsv");
        if (lsv == null) return;

        var missing = Assert.Throws<SaveFormatException>(() => HonourProfile.Read("/tmp/does-not-exist-profile8.lsf"));
        Assert.Contains("profile8.lsf", missing.Message);

        var package = LspkPackage.Read(lsv);
        string meta = Path.Combine(Path.GetTempPath(), "bg3-meta-" + Guid.NewGuid().ToString("N") + ".lsf");
        File.WriteAllBytes(meta, package.Require("meta.lsf").Uncompressed);
        try
        {
            var error = Assert.Throws<SaveFormatException>(() => HonourProfile.Read(meta));
            Assert.Contains("DisabledSingleSaveSessions", error.Message);
        }
        finally
        {
            File.Delete(meta);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Quicksave_reads_stored_inspiration_and_tadpole_points()
    {
        string? lsv = Existing("/tmp/saves/quicksave_286.lsv");
        if (lsv == null) return;

        var loaded = new SaveService().Load(lsv);
        Assert.Equal(4, loaded.Inspiration);
        Assert.Equal(1, loaded.Tadpoles);
    }

    private static string? Existing(string path) => File.Exists(path) ? path : null;
}
