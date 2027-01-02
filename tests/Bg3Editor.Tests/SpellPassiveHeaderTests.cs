using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class SpellPassiveHeaderTests
{
    [Fact, Trait("Category", "Core")]
    public void Forest_save_reads_known_spells_with_readable_names()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        var loaded = new SaveService().Load(lsv);
        var hero = loaded.Characters.First(c => c.InParty);
        Assert.True(hero.KnownSpells.Count > 0);
        Assert.Contains(hero.KnownSpells, spell => spell.Prototype == "Projectile_Jump");
        Assert.All(hero.KnownSpells, spell =>
        {
            Assert.False(string.IsNullOrWhiteSpace(spell.Name));
            Assert.False(FeatNames.LooksLikeGuid(spell.Name));
            Assert.DoesNotContain("_", spell.Name);
        });
        Assert.Contains(hero.KnownSpells, spell => spell.Name == "Jump" && spell.Prepared);
        Assert.Equal(17755u, loaded.Header.TimeStamp);
        Assert.Equal(17755u, loaded.Header.CurrentGameTime);
        Assert.Equal("4h 55m", SaveHeader.FormatPlaytime(loaded.Header.PlaySeconds));
        Assert.DoesNotContain(loaded.Header.Issues, issue => issue.Field == "Playtime");
    }

    [Fact, Trait("Category", "Core")]
    public void Baseline_saves_read_spell_books_and_matching_playtime()
    {
        foreach (var path in new[]
        {
            "/tmp/shield-compare/fresh/fresh-original.lsv",
            "/tmp/saves/quicksave_286.lsv",
            "/tmp/saves/honour.lsv",
            "/tmp/saves/sample.lsv",
            "/tmp/b821-shield/story/Blighted Village - 8h 21m.lsv"
        })
        {
            string? lsv = Existing(path);
            if (lsv == null) continue;
            var loaded = new SaveService().Load(lsv);
            Assert.NotNull(loaded.Header.TimeStamp);
            Assert.Equal(loaded.Header.TimeStamp, loaded.Header.CurrentGameTime);
            Assert.Contains(loaded.Characters, c => c.KnownSpells.Count > 0);
            Assert.All(loaded.Characters.SelectMany(c => c.KnownSpells), spell =>
            {
                Assert.False(FeatNames.LooksLikeGuid(spell.Name));
                Assert.DoesNotContain("_", spell.Name);
            });
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Spell_add_and_remove_are_refused_and_leave_the_save_unchanged()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var copy = CopySave(dir, lsv, "Forest");
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var hero = loaded.Characters.First(c => c.InParty);

        var add = Assert.Throws<SaveFormatException>(() => service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, AddedSpells = { "Bless" } } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
        Assert.Contains("refused", add.Message, StringComparison.OrdinalIgnoreCase);

        var remove = Assert.Throws<SaveFormatException>(() => service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, RemovedSpells = { "Jump" } } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
        Assert.Contains("refused", remove.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
    }

    [Fact, Trait("Category", "Core")]
    public void Quick_save_reads_forbidden_knowledge_and_round_trips_a_script_passive()
    {
        string? lsv = Existing("/tmp/saves/quicksave_286.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var copy = CopySave(dir, lsv, "Quick");
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var owner = loaded.Characters.First(c =>
            c.ScriptPassives.Any(id => id.Equals("CTY_NecromancyOfThay_ForbiddenKnowledge_Passive", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("Forbidden Knowledge", PassiveNames.Display("CTY_NecromancyOfThay_ForbiddenKnowledge_Passive"));

        var recipient = loaded.Characters.First(c =>
            c.EntityId != owner.EntityId
            && !c.ScriptPassives.Any(id => id.Equals("CTY_NecromancyOfThay_ForbiddenKnowledge_Passive", StringComparison.OrdinalIgnoreCase)));

        var added = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = recipient.EntityId,
                    AddedPassives = { "Forbidden Knowledge" }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var afterAdd = service.Load(Path.Combine(added.NewSaveFolder, added.NewSaveName + ".lsv"));
        var granted = afterAdd.Characters.First(c => c.EntityId == recipient.EntityId);
        Assert.Contains(granted.ScriptPassives, id => id.Equals("CTY_NecromancyOfThay_ForbiddenKnowledge_Passive", StringComparison.OrdinalIgnoreCase));

        var removed = service.Export(Path.Combine(added.NewSaveFolder, added.NewSaveName + ".lsv"), new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = recipient.EntityId,
                    RemovedPassives = { "Forbidden Knowledge" }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var afterRemove = service.Load(Path.Combine(removed.NewSaveFolder, removed.NewSaveName + ".lsv"));
        var stripped = afterRemove.Characters.First(c => c.EntityId == recipient.EntityId);
        Assert.DoesNotContain(stripped.ScriptPassives, id => id.Equals("CTY_NecromancyOfThay_ForbiddenKnowledge_Passive", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(afterRemove.Characters.First(c => c.EntityId == owner.EntityId).ScriptPassives,
            id => id.Equals("CTY_NecromancyOfThay_ForbiddenKnowledge_Passive", StringComparison.OrdinalIgnoreCase));
    }

    [Fact, Trait("Category", "Core")]
    public void Story_buffs_that_are_not_script_passives_are_refused()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var copy = CopySave(dir, lsv, "Forest");
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var hero = loaded.Characters.First(c => c.InParty);

        foreach (var name in new[] { "Auntie Ethel's Boon (Charisma)", "Volo's Ersatz Eye", "Loviatar's Love", "Brand of the Absolute", "Githzerai Mind Barrier", "Patriar's Memory" })
        {
            var error = Assert.Throws<SaveFormatException>(() => service.Export(copy, new SaveEditRequest
            {
                Characters = { new CharacterEdit { EntityId = hero.EntityId, AddedPassives = { name } } }
            }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
            Assert.Contains("not written", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
    }

    [Fact, Trait("Category", "Core")]
    public void Overflowed_playtime_is_detected_and_repaired_on_a_copy()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var copy = CopySave(dir, lsv, "Forest");
        CorruptPlaytime(copy, uint.MaxValue);
        var before = SHA256.HashData(File.ReadAllBytes(copy));

        var service = new SaveService();
        var loaded = service.Load(copy);
        Assert.Equal(uint.MaxValue, loaded.Header.TimeStamp);
        Assert.Equal(uint.MaxValue, loaded.Header.CurrentGameTime);
        Assert.True(loaded.Header.PlaytimeOverflow);
        Assert.Equal("1193046h 28m", SaveHeader.FormatPlaytime(loaded.Header.PlaySeconds));
        Assert.Contains(loaded.Header.Issues, issue => issue.Message.Contains("overflowed", StringComparison.OrdinalIgnoreCase));

        var result = service.Export(copy, new SaveEditRequest
        {
            PlayHours = 4,
            PlayMinutes = 52
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));

        var edited = service.Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        Assert.Equal(4u * 3600u + 52u * 60u, edited.Header.TimeStamp);
        Assert.Equal(edited.Header.TimeStamp, edited.Header.CurrentGameTime);
        Assert.False(edited.Header.PlaytimeOverflow);
        Assert.Equal("4h 52m", SaveHeader.FormatPlaytime(edited.Header.PlaySeconds));
        Assert.DoesNotContain(edited.Header.Issues, issue => issue.Field == "Playtime");
    }

    [Fact, Trait("Category", "Core")]
    public void Header_repair_syncs_save_info_labels_to_the_meta_header()
    {
        string? lsv = Existing("/tmp/forest/forest-3h19m.lsv");
        if (lsv == null) return;

        using var dir = new TempDir();
        var copy = CopySave(dir, lsv, "Forest");
        MismatchSaveInfo(copy);
        var service = new SaveService();
        var loaded = service.Load(copy);
        Assert.Contains(loaded.Header.Issues, issue => issue.CanSync);

        var result = service.Export(copy, new SaveEditRequest { SyncHeader = true },
            Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var edited = service.Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        Assert.DoesNotContain(edited.Header.Issues, issue => issue.CanSync);
        Assert.Equal(edited.Header.MetaGameVersion, edited.Header.SaveInfoVersion);
        Assert.Equal(edited.Header.MetaLevel, edited.Header.SaveInfoLevel);
        Assert.Equal(17755u, edited.Header.TimeStamp);
    }

    private static string CopySave(TempDir dir, string lsv, string name)
    {
        var folder = Path.Combine(dir.Path, "story", name);
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, name + ".lsv");
        File.Copy(lsv, copy);
        return copy;
    }

    private static void CorruptPlaytime(string lsv, uint seconds)
    {
        var package = LspkPackage.Read(lsv);
        SaveHeader.WritePlaytime(package, seconds);
        File.WriteAllBytes(lsv, package.Write());
    }

    private static void MismatchSaveInfo(string lsv)
    {
        var package = LspkPackage.Read(lsv);
        var file = package.Require("SaveInfo.json");
        var node = JsonNode.Parse(file.Uncompressed)!.AsObject();
        node["Current Level"] = "Nowhere";
        node["Difficulty"] = new JsonArray("DifficultyHard", "RulesetHonour");
        package.Replace("SaveInfo.json", Encoding.UTF8.GetBytes(node.ToJsonString()));
        File.WriteAllBytes(lsv, package.Write());
    }

    private static string? Existing(string path) => File.Exists(path) ? path : null;
}
