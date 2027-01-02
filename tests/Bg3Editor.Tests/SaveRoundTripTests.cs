using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class SaveRoundTripTests
{
    [Fact, Trait("Category", "Core")]
    public void Loader_parses_a_generated_patch8_save()
    {
        using var dir = new TempDir();
        var lsv = SyntheticSave.Write(dir.Path, zlib: false);
        var loaded = new SaveService().Load(lsv);
        Assert.Equal("4.1.1.7209685", loaded.GameVersion);
        Assert.Single(loaded.Characters);
        Assert.Equal(300, loaded.Characters[0].Experience);
        Assert.Equal(2, loaded.Characters[0].Level);
        Assert.Equal(15, loaded.Characters[0].Abilities.Strength);
    }

    [Fact, Trait("Category", "Core")]
    public void Unedited_export_copies_the_save_bytes_and_leaves_the_original_alone()
    {
        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "story", "Hero__Camp");
        Directory.CreateDirectory(source);
        var lsv = SyntheticSave.Write(source, zlib: false, fileName: "Camp.lsv");
        File.WriteAllText(Path.Combine(source, "Camp.webp"), "picture");
        var before = Snapshot(source);

        var result = new SaveService().Export(lsv, new SaveEditRequest(), Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, Snapshot(source));
        Assert.True(Directory.Exists(result.BackupFolder));
        Assert.Equal(before["Camp.lsv"], SHA256.HashData(File.ReadAllBytes(Path.Combine(result.BackupFolder, "Camp.lsv"))));
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        Assert.Equal("Camp - Edited 1", result.NewSaveName);
        Assert.Equal(before["Camp.lsv"], SHA256.HashData(File.ReadAllBytes(lsv)));
        var writtenPackage = LspkPackage.Read(written);
        using (var info = JsonDocument.Parse(writtenPackage.Require("SaveInfo.json").Uncompressed))
            Assert.Equal("Camp - Edited 1", info.RootElement.GetProperty("Save Name").GetString());
        Assert.True(File.Exists(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".webp")));
    }

    [Fact, Trait("Category", "Core")]
    public void Edited_save_round_trips_and_checksums_validate()
    {
        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "story", "Hero__Camp");
        Directory.CreateDirectory(source);
        var lsv = SyntheticSave.Write(source, zlib: false, fileName: "Camp.lsv");
        var service = new SaveService();
        var loaded = service.Load(lsv);
        var hero = loaded.Characters[0];

        var result = service.Export(lsv, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    Experience = 900,
                    Level = 3,
                    Abilities = new AbilityScores
                    {
                        Strength = 16,
                        Dexterity = hero.Abilities.Dexterity,
                        Constitution = hero.Abilities.Constitution,
                        Intelligence = hero.Abilities.Intelligence,
                        Wisdom = hero.Abilities.Wisdom,
                        Charisma = hero.Abilities.Charisma
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        var edited = service.Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        Assert.Equal(900, edited.Characters[0].Experience);
        Assert.Equal(16, edited.Characters[0].Abilities.Strength);
        Assert.Equal(hero.AllocatedPoints[0] + 1, edited.Characters[0].AllocatedPoints[0]);

        var package = LspkPackage.Read(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        NewAgeBlob.FromGlobals(globals).VerifyChecksum();
        Assert.Equal(300, service.Load(lsv).Characters[0].Experience);
    }

    [Fact, Trait("Category", "Core")]
    public void Pre_patch_8_saves_are_refused_in_plain_english()
    {
        using var dir = new TempDir();
        var lsv = SyntheticSave.Write(dir.Path, zlib: true);
        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Load(lsv));
        Assert.Contains("before Patch 8", error.Message);
        Assert.Contains("save again", error.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void Real_public_saves_parse_and_round_trip_when_present()
    {
        var root = Environment.GetEnvironmentVariable("BG3_REAL_SAVES");
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return;

        var service = new SaveService();
        foreach (var lsv in Directory.GetFiles(root, "*.lsv"))
        {
            var loaded = service.Load(lsv);
            Assert.NotEmpty(loaded.Characters);
            Assert.All(loaded.Characters, c => Assert.InRange(c.Level, 1, 12));

            using var dir = new TempDir();
            var folder = Path.Combine(dir.Path, "Hero__Sample");
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, "Sample.lsv");
            File.Copy(lsv, copy);
            var before = File.ReadAllBytes(copy);
            var hero = loaded.Characters.First(c => c.InParty);
            var result = service.Export(copy, new SaveEditRequest
            {
                Characters =
                {
                    new CharacterEdit { EntityId = hero.EntityId, Experience = hero.Experience + 1 }
                }
            }, Path.Combine(dir.Path, "backups"), dir.Path);

            Assert.Equal(before, File.ReadAllBytes(copy));
            var edited = service.Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
            Assert.Equal(hero.Experience + 1, edited.Characters.First(c => c.EntityId == hero.EntityId).Experience);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Real_public_saves_keep_edited_fields_and_leave_the_original_alone()
    {
        var root = Environment.GetEnvironmentVariable("BG3_REAL_SAVES");
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            root = "/tmp/saves";
        if (!Directory.Exists(root)) return;

        var saves = Directory.GetFiles(root, "*.lsv");
        if (saves.Length == 0) return;

        var service = new SaveService();
        foreach (var lsv in saves)
        {
            var loaded = service.Load(lsv);
            var hero = loaded.Characters.First(c => c.InParty);
            var companion = loaded.Characters.FirstOrDefault(c => c.CanEditApproval);
            var stacked = loaded.Characters.SelectMany(c => c.Stacks.Select(s => (c, s))).FirstOrDefault();

            using var dir = new TempDir();
            var folder = Path.Combine(dir.Path, "story", "Hero__Sample");
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, "Sample.lsv");
            File.Copy(lsv, copy);
            File.WriteAllText(Path.Combine(folder, "Sample.webp"), "picture");
            var before = Snapshot(folder);

            var abilities = new AbilityScores
            {
                Strength = Math.Min(30, hero.Abilities.Strength + 1),
                Dexterity = hero.Abilities.Dexterity,
                Constitution = hero.Abilities.Constitution,
                Intelligence = hero.Abilities.Intelligence,
                Wisdom = hero.Abilities.Wisdom,
                Charisma = hero.Abilities.Charisma
            };
            var edits = new List<CharacterEdit>
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    Experience = hero.Experience + 25,
                    Level = hero.Level < 12 ? hero.Level + 1 : hero.Level,
                    Abilities = abilities,
                    Gold = hero.Gold > 0 ? hero.Gold + 50 : null
                }
            };
            if (companion != null)
            {
                edits.Add(new CharacterEdit
                {
                    EntityId = companion.EntityId,
                    Approval = companion.Approval == 40 ? 41 : 40
                });
            }
            if (stacked.s != null)
            {
                var owner = edits.FirstOrDefault(e => e.EntityId == stacked.c.EntityId);
                if (owner == null)
                {
                    owner = new CharacterEdit { EntityId = stacked.c.EntityId };
                    edits.Add(owner);
                }
                owner.StackAmounts = new Dictionary<string, int> { [stacked.s.ItemEntity] = stacked.s.Amount + 1 };
            }

            var result = service.Export(copy, new SaveEditRequest { Characters = edits }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
            Assert.Equal(before, Snapshot(folder));
            Assert.True(File.Exists(Path.Combine(result.BackupFolder, "Sample.lsv")));

            var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
            var edited = service.Load(editedPath);
            var editedHero = edited.Characters.First(c => c.EntityId == hero.EntityId);
            Assert.Equal(hero.Experience + 25, editedHero.Experience);
            Assert.Equal(abilities.Strength, editedHero.Abilities.Strength);
            Assert.Equal(hero.AllocatedPoints[0] + (abilities.Strength - hero.Abilities.Strength), editedHero.AllocatedPoints[0]);
            if (hero.Level < 12)
            {
                Assert.Equal(hero.Level, editedHero.Level);
                Assert.Equal(hero.Level + 1, editedHero.EntitledLevel);
            }
            if (hero.Gold > 0)
                Assert.Equal(hero.Gold + 50, editedHero.Gold);
            if (companion != null)
                Assert.Equal(companion.Approval == 40 ? 41 : 40, edited.Characters.First(c => c.EntityId == companion.EntityId).Approval);
            if (stacked.s != null)
            {
                var editedOwner = edited.Characters.First(c => c.EntityId == stacked.c.EntityId);
                Assert.Equal(stacked.s.Amount + 1, editedOwner.Stacks.First(s => s.ItemEntity == stacked.s.ItemEntity).Amount);
            }

            var package = LspkPackage.Read(editedPath);
            var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
            NewAgeBlob.FromGlobals(globals).VerifyChecksum();
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Sample_save_can_gain_a_potion_stack_a_weapon_and_gold_when_present()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var hero = service.Load(copy).Characters.Single(c => c.InParty);

        var unchanged = service.Export(copy, new SaveEditRequest(), Path.Combine(dir.Path, "backups0"), Path.Combine(dir.Path, "story-copy"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.Equal("Nautiloid - Edited 1", unchanged.NewSaveName);
        var unchangedPackage = LspkPackage.Read(Path.Combine(unchanged.NewSaveFolder, unchanged.NewSaveName + ".lsv"));
        using (var info = JsonDocument.Parse(unchangedPackage.Require("SaveInfo.json").Uncompressed))
            Assert.Equal("Nautiloid - Edited 1", info.RootElement.GetProperty("Save Name").GetString());

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition { Stats = "OBJ_Potion_Healing", DisplayName = "Potion of Healing", Amount = 3 },
                        new ItemAddition { Stats = "WPN_Longsword_1", DisplayName = "Longsword +1", Amount = 1 },
                        new ItemAddition { Stats = "OBJ_GoldPile", DisplayName = "Gold", Amount = 250 }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var edited = service.Load(editedPath);
        var again = edited.Characters.Single(c => c.EntityId == hero.EntityId);
        Assert.Equal(250, again.Gold);
        Assert.Contains(again.Stacks, s => s.Name == "OBJ_Potion_Healing" && s.Amount == 3);
        Assert.Contains(again.CarriedItems, name => name == "WPN_Longsword_1");
        var package = LspkPackage.Read(editedPath);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        NewAgeBlob.FromGlobals(globals).VerifyChecksum();
    }

    [Fact, Trait("Category", "Core")]
    public void Sample_save_can_set_every_ability_score_to_20()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var hero = loaded.Characters.Single(c => c.InParty);
        Assert.Equal("Tav Test", hero.DisplayName);
        Assert.Equal("Drow_Seldarine", hero.Race);
        Assert.Equal("Paladin", hero.ClassName);
        Assert.Equal("Ancients", hero.Subclass);
        Assert.Equal(1, hero.Level);
        Assert.Equal(new[] { 17, 12, 14, 8, 10, 14 }, hero.Abilities.ToArray());
        Assert.Equal(new[] { 7, 4, 5, 0, 2, 6 }, hero.AllocatedPoints);

        var bonuses = new int[6];
        var scores = hero.Abilities.ToArray();
        for (int i = 0; i < 6; i++)
            bonuses[i] = scores[i] - 8 - hero.AllocatedPoints[i];

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    Abilities = new AbilityScores
                    {
                        Strength = 20, Dexterity = 20, Constitution = 20,
                        Intelligence = 20, Wisdom = 20, Charisma = 20
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var again = service.Load(editedPath).Characters.Single(c => c.EntityId == hero.EntityId);
        Assert.Equal(new[] { 20, 20, 20, 20, 20, 20 }, again.Abilities.ToArray());
        for (int i = 0; i < 6; i++)
            Assert.Equal(20, 8 + again.AllocatedPoints[i] + bonuses[i]);
        var package = LspkPackage.Read(editedPath);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        NewAgeBlob.FromGlobals(globals).VerifyChecksum();
    }

    [Fact, Trait("Category", "Core")]
    public void Sample_save_can_set_every_base_ability_score_to_20()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var hero = service.Load(copy).Characters.Single(c => c.InParty);
        Assert.Equal(new[] { 15, 12, 13, 8, 10, 14 }, hero.BaseAbilities.ToArray());
        Assert.Equal(new[] { 2, 0, 1, 0, 0, 0 }, hero.AbilityBonuses);

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    BaseAbilities = new AbilityScores
                    {
                        Strength = 20, Dexterity = 20, Constitution = 20,
                        Intelligence = 20, Wisdom = 20, Charisma = 20
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var again = service.Load(editedPath).Characters.Single(c => c.EntityId == hero.EntityId);
        Assert.Equal(new[] { 20, 20, 20, 20, 20, 20 }, again.BaseAbilities.ToArray());
        Assert.Equal(new[] { 12, 12, 12, 12, 12, 12 }, again.AllocatedPoints);
        Assert.Equal(new[] { 22, 20, 21, 20, 20, 20 }, again.Abilities.ToArray());
        Assert.Equal(new[] { 2, 0, 1, 0, 0, 0 }, again.AbilityBonuses);
        var package = LspkPackage.Read(editedPath);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        NewAgeBlob.FromGlobals(globals).VerifyChecksum();
    }

    [Fact, Trait("Category", "Core")]
    public void An_item_missing_from_the_save_is_skipped_when_the_game_folder_is_absent()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var hero = new SaveService().Load(copy).Characters.Single(c => c.InParty);
        // v1.0.2: the item is skipped and reported; the rest of the save is kept.
        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = Path.Combine(dir.Path, "no-game"),
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition { Stats = "WPN_Dart", DisplayName = "Dart", Amount = 1 }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        Assert.Equal(0, result.ItemsAdded);
        var skipped = Assert.Single(result.SkippedItems);
        Assert.Equal("Dart", skipped.DisplayName);
        Assert.Contains("not an item", skipped.Detail);
    }

    [Fact, Trait("Category", "Core")]
    public void Steam_library_folders_and_stats_parents_are_read()
    {
        var libraries = GameInstall.ParseLibraryFolders("""
            "libraryfolders"
            {
                "0" { "path" "C:\\Program Files (x86)\\Steam" }
                "1" { "path" "D:\\SteamLibrary" }
            }
            """);
        Assert.Contains(@"C:\Program Files (x86)\Steam", libraries);
        Assert.Contains(@"D:\SteamLibrary", libraries);

        var stats = new Dictionary<string, GameItemCatalog.StatsEntry>(StringComparer.OrdinalIgnoreCase);
        GameItemCatalog.ReadStats("""
            new entry "WPN_Longsword"
            type "Weapon"
            data "Rarity" "Common"
            data "MaxStackAmount" "1"

            new entry "WPN_Longsword_2"
            type "Weapon"
            using "WPN_Longsword"
            data "Rarity" "Rare"
            """, stats);
        Assert.Equal("Rare", stats["WPN_Longsword_2"].Value("Rarity"));
        Assert.Equal("1", stats["WPN_Longsword_2"].Value("MaxStackAmount"));
    }

    [Fact, Trait("Category", "Core")]
    public void A_synthetic_game_folder_can_supply_an_item_missing_from_the_save()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteSyntheticGame(game);
        var templates = GameItemCatalog.Read(game);
        var blade = Assert.Single(templates, t => t.Stats == "WPN_Editor_Test_Blade");
        Assert.Equal("Editor Test Blade", blade.DisplayName);
        Assert.Equal("Rare", blade.Rarity);
        Assert.Equal("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0001", blade.Template);

        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var hero = service.Load(copy).Characters.Single(c => c.InParty);
        var originalIds = ItemAdder.ReadFactoryItems(LsfDocument.Read(LspkPackage.Read(copy).Require("Globals.lsf").Uncompressed))
            .Select(i => i.EntityId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var result = service.Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition
                        {
                            Stats = "WPN_Editor_Test_Blade",
                            Template = blade.Template,
                            DisplayName = blade.DisplayName,
                            Amount = 1
                        }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var package = LspkPackage.Read(editedPath);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        NewAgeBlob.FromGlobals(globals).VerifyChecksum();
        var added = ItemAdder.ReadFactoryItems(globals).Where(i => i.Stats == "WPN_Editor_Test_Blade").ToList();
        var item = Assert.Single(added);
        Assert.Equal(blade.Template, item.Template);
        Assert.DoesNotContain(item.EntityId, originalIds);
        var again = service.Load(editedPath).Characters.Single(c => c.EntityId == hero.EntityId);
        Assert.Contains(again.CarriedItems, name => name == "WPN_Editor_Test_Blade");
        AssertCopiedFromKind(editedPath, "WPN_Editor_Test_Blade", "weapon-melee", mustNotHave: "game.stats.v0.HealthComponent");
    }

    [Fact, Trait("Category", "Core")]
    public void A_game_item_is_copied_from_a_real_item_of_the_same_kind()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteSyntheticGame(game, cloak: true);
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var hero = new SaveService().Load(copy).Characters.Single(c => c.InParty);

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition
                        {
                            Stats = "ARM_Editor_Test_Cloak",
                            Template = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0002",
                            DisplayName = "Editor Test Cloak",
                            Amount = 1
                        }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        AssertCopiedFromKind(editedPath, "ARM_Editor_Test_Cloak", "cloak", mustNotHave: "game.stats.v0.HealthComponent");
        var package = LspkPackage.Read(editedPath);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var added = ItemAdder.ReadFactoryItems(globals).Single(i => i.Stats == "ARM_Editor_Test_Cloak");
        int entity = blob.EntityIndex[added.EntityId];
        Assert.False(blob.TryOwnerRow("game.improvisedweapon.v0.CanBeWieldedComponent", entity, out _));
        Assert.Equal("Item_Editor_Test_Cloak", ReadIcon(blob, entity));
        Assert.DoesNotContain("Potion_Destroy", FactoryText(globals, added.EntityId));
        Assert.DoesNotContain("GrenadeDestroy", FactoryText(globals, added.EntityId));
    }

    [Fact, Trait("Category", "Core")]
    public void A_game_item_with_no_matching_real_item_is_skipped_and_reported()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteSyntheticGame(game, wings: true);
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var hero = new SaveService().Load(copy).Characters.Single(c => c.InParty);

        // v1.0.2: the item is skipped and listed for the popup instead of refusing the whole save.
        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition
                        {
                            Stats = "ARM_Editor_Test_Wings",
                            Template = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0003",
                            DisplayName = "Editor Test Wings",
                            Amount = 1
                        }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(1, result.ItemsRequested);
        Assert.Equal(0, result.ItemsAdded);
        var skipped = Assert.Single(result.SkippedItems);
        Assert.Equal("Editor Test Wings", skipped.DisplayName);
        Assert.Contains("no real", skipped.Detail);
        Assert.NotNull(RefusedItems.Summary(result));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        string newSave = Directory.GetFiles(result.NewSaveFolder, "*.lsv").Single();
        var written = ItemAdder.ReadFactoryItems(LsfDocument.Read(LspkPackage.Read(newSave).Require("Globals.lsf").Uncompressed));
        Assert.DoesNotContain(written, item => item.Template.Equals("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0003", StringComparison.OrdinalIgnoreCase));
    }

    [Fact, Trait("Category", "Core")]
    public void Sample_save_can_add_giantslayer_hellrider_and_blood_of_lathander()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        Assert.Equal("weapon-greatsword", ItemKind.Of("MAG_Giantslayer_Greatsword", "Melee Main Weapon", "Weapon", "Item_MAG_Giantslayer_Greatsword"));
        Assert.Equal("weapon-longbow", ItemKind.Of("MAG_WYR_Hellrider_Longbow", "Ranged Main Weapon", "Weapon", "Item_WPN_HUM_Longbow_A_1"));
        Assert.Equal("weapon-mace", ItemKind.Of("CRE_BloodOfLathander", "Melee Main Weapon", "Weapon", "Item_WPN_HUM_Sun_Mace_A"));
        Assert.Equal("ranged", ItemKind.WeaponRole("MAG_WYR_Hellrider_Longbow", "Ranged Main Weapon", "Item_WPN_HUM_Longbow_A_1"));
        Assert.Equal("melee", ItemKind.WeaponRole("WPN_Warhammer", "", "Item_WPN_HUM_WarHammer_A_0"));
        Assert.Equal("thrown", ItemKind.WeaponRole("WPN_Javelin", "", "Item_WPN_HUM_Javelin_A_0"));

        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteSyntheticGame(game, weapons: true);
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var hero = new SaveService().Load(copy).Characters.Single(c => c.InParty);
        var original = ItemAdder.ReadFactoryItems(ReadGlobals(copy));
        Assert.Contains(original, item => item.Stats == "MAG_GreaterSilver_Greatsword");
        Assert.DoesNotContain(original, item => item.Stats is "MAG_Giantslayer_Greatsword" or "MAG_WYR_Hellrider_Longbow" or "CRE_BloodOfLathander");

        var weapons = new[]
        {
            ("MAG_Giantslayer_Greatsword", "7219fca3-5f41-43a0-8253-f4c09d8b6308", "Balduran's Giantslayer"),
            ("MAG_WYR_Hellrider_Longbow", "75c90d55-c262-446d-937c-8adbef1e3e93", "Hellrider Longbow"),
            ("CRE_BloodOfLathander", "7b961f08-46c1-46b1-99bc-c59283831a0b", "The Blood of Lathander")
        };
        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = weapons.Select(weapon => new ItemAddition
                    {
                        Stats = weapon.Item1,
                        Template = weapon.Item2,
                        DisplayName = weapon.Item3,
                        Amount = 1
                    }).ToList()
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var globals = ReadGlobals(editedPath);
        var blob = NewAgeBlob.FromGlobals(globals);
        blob.VerifyChecksum();
        InventoryGuard.Validate(blob);
        var again = new SaveService().Load(editedPath).Characters.Single(c => c.EntityId == hero.EntityId);
        foreach (var weapon in weapons)
        {
            var added = Assert.Single(ItemAdder.ReadFactoryItems(globals), item => item.Stats == weapon.Item1 && item.Template.Equals(weapon.Item2, StringComparison.OrdinalIgnoreCase));
            int entity = blob.EntityIndex[added.EntityId];
            Assert.True(blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _));
            Assert.False(blob.TryOwnerRow("game.stats.v0.HealthComponent", entity, out _));
            Assert.False(blob.TryOwnerRow("game.inventory.v0.InventoryPropertyIsDroppedOnDeathComponent", entity, out _));
            Assert.False(blob.TryOwnerRow("game.inventory.v0.InventoryPropertyIsTradableComponent", entity, out _));
            Assert.False(blob.TryOwnerRow("game.pickpocket.v0.InventoryPropertyCanBePickpocketedComponent", entity, out _));
            Assert.Contains(again.CarriedItems, name => name == weapon.Item1);
            Assert.Equal(weapon.Item2, added.Template);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Forest_save_keeps_companion_classes_and_stacked_inventory_slots()
    {
        var lsv = FindForestSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);

        var tav = loaded.Characters.Single(c => c.DisplayName == "Tav Test");
        var astarion = loaded.Characters.Single(c => c.DisplayName == "Astarion");
        var karlach = loaded.Characters.Single(c => c.DisplayName == "Karlach");
        var laezel = loaded.Characters.Single(c => c.DisplayName == "Lae'zel");
        Assert.Equal("Drow_Seldarine", tav.Race);
        Assert.Equal("Paladin", tav.ClassName);
        Assert.Equal("Ancients", tav.Subclass);
        Assert.Equal("Elf_HighElf", astarion.Race);
        Assert.Equal("Rogue", astarion.ClassName);
        Assert.Equal("Assassin", astarion.Subclass);
        Assert.Equal("Tiefling_Zariel", karlach.Race);
        Assert.Equal("Barbarian", karlach.ClassName);
        Assert.Equal("", karlach.Subclass);
        Assert.Equal(1, karlach.Level);
        Assert.Equal("Githyanki", laezel.Race);
        Assert.Equal("Fighter", laezel.ClassName);
        Assert.Equal("Champion", laezel.Subclass);

        var original = ReadBlob(copy);
        InventoryGuard.Validate(original);
        Assert.Equal(40, MemberSlot(original, "8fbfed25-a77f-f78f-0cc1-20088d287594"));

        var leveled = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit { EntityId = karlach.EntityId, Level = 12, Experience = 100000 }
            }
        }, Path.Combine(dir.Path, "backups-level"), Path.Combine(dir.Path, "story-level"));
        var leveledKarlach = service.Load(Path.Combine(leveled.NewSaveFolder, leveled.NewSaveName + ".lsv"))
            .Characters.Single(c => c.EntityId == karlach.EntityId);
        Assert.Equal(1, leveledKarlach.Level);
        Assert.Equal(12, leveledKarlach.EntitledLevel);
        Assert.Equal(100000, leveledKarlach.Experience);

        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteSyntheticGame(game, cloak: true, gloves: true);
        var added = service.Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = karlach.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition
                        {
                            Stats = "ARM_Editor_Test_Cloak",
                            Template = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0002",
                            DisplayName = "Editor Test Cloak",
                            Amount = 1
                        },
                        new ItemAddition
                        {
                            Stats = "ARM_Editor_Test_Gloves",
                            Template = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0004",
                            DisplayName = "Editor Test Gloves",
                            Amount = 1
                        }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups-add"), Path.Combine(dir.Path, "story-add"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var addedPath = Path.Combine(added.NewSaveFolder, added.NewSaveName + ".lsv");
        var addedBlob = ReadBlob(addedPath);
        InventoryGuard.Validate(addedBlob);
        addedBlob.VerifyGameLayout();
        Assert.Equal(40, MemberSlot(addedBlob, "8fbfed25-a77f-f78f-0cc1-20088d287594"));
        var reloaded = service.Load(addedPath);
        var again = reloaded.Characters.Single(c => c.EntityId == karlach.EntityId);
        Assert.Contains(again.CarriedItems, name => name == "ARM_Editor_Test_Cloak");
        Assert.Contains(again.CarriedItems, name => name == "ARM_Editor_Test_Gloves");
        Assert.Equal("Barbarian", again.ClassName);
        var named = reloaded.Characters.Single(c => c.DisplayName == "Lae'zel");
        Assert.Equal("Githyanki", named.Race);
        Assert.Equal("Fighter", named.ClassName);
        Assert.Equal("Champion", named.Subclass);
    }

    [Fact, Trait("Category", "Core")]
    public void Forest_v2_save_keeps_owner_indexes_when_an_item_is_added()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var karlach = loaded.Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal("Tiefling_Zariel", karlach.Race);
        Assert.Equal("Barbarian", karlach.ClassName);
        Assert.Equal("BerserkerPath", karlach.Subclass);
        Assert.Equal(3, karlach.Level);
        Assert.Equal(23, karlach.Abilities.Constitution);

        var original = ReadBlob(copy);
        AssertOwnerIndexesMatch(original);

        var leveled = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit { EntityId = karlach.EntityId, Level = 12, Experience = 100000 }
            }
        }, Path.Combine(dir.Path, "backups-level"), Path.Combine(dir.Path, "story-level"));
        var leveledKarlach = service.Load(Path.Combine(leveled.NewSaveFolder, leveled.NewSaveName + ".lsv"))
            .Characters.Single(c => c.EntityId == karlach.EntityId);
        Assert.Equal(3, leveledKarlach.Level);
        Assert.Equal(12, leveledKarlach.EntitledLevel);
        Assert.Equal(100000, leveledKarlach.Experience);
        Assert.Equal("BerserkerPath", leveledKarlach.Subclass);

        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteSyntheticGame(game, cloak: true);
        var added = service.Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = karlach.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition
                        {
                            Stats = "ARM_Editor_Test_Cloak",
                            Template = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0002",
                            DisplayName = "Editor Test Cloak",
                            Amount = 1
                        }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups-add"), Path.Combine(dir.Path, "story-add"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var addedPath = Path.Combine(added.NewSaveFolder, added.NewSaveName + ".lsv");
        var addedBlob = ReadBlob(addedPath);
        AssertOwnerIndexesMatch(addedBlob);
        InventoryGuard.Validate(addedBlob);
        addedBlob.VerifyGameLayout();
        var again = service.Load(addedPath).Characters.Single(c => c.EntityId == karlach.EntityId);
        Assert.Contains(again.CarriedItems, name => name == "ARM_Editor_Test_Cloak");
        Assert.Equal("BerserkerPath", again.Subclass);
        Assert.Equal(23, again.Abilities.Constitution);
    }

    [Fact, Trait("Category", "Core")]
    public void Forest_v2_stats_edit_matches_the_v8_save_bytes()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;
        Assert.Equal("abb274a17d7738a4a89f4bc4a2e61b28cec18d33f5eaadf17b3ee98a1e264ad0", Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(lsv))).ToLowerInvariant());

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest - 3h 19m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest - 3h 19m.lsv");
        File.Copy(lsv, copy);
        var service = new SaveService();
        var karlach = service.Load(copy).Characters.Single(c => c.DisplayName == "Karlach");
        var result = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit { EntityId = karlach.EntityId, Level = 12, Experience = 100000 }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal("abb274a17d7738a4a89f4bc4a2e61b28cec18d33f5eaadf17b3ee98a1e264ad0", Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(copy))).ToLowerInvariant());
        Assert.True(Directory.Exists(result.BackupFolder));
        Assert.Equal("Forest - 3h 19m - Edited 1", result.NewSaveName);
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var original = LspkPackage.Read(copy);
        var edited = LspkPackage.Read(written);
        foreach (var file in original.Files)
        {
            if (file.Name is "Globals.lsf" or "SaveInfo.json") continue;
            Assert.Equal(file.Uncompressed, edited.Require(file.Name).Uncompressed);
        }
        using (var info = JsonDocument.Parse(edited.Require("SaveInfo.json").Uncompressed))
            Assert.Equal("Forest - 3h 19m - Edited 1", info.RootElement.GetProperty("Save Name").GetString());
        var again = service.Load(written).Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal(12, again.EntitledLevel);
        Assert.Equal(100000, again.Experience);
        NewAgeBlob.FromGlobals(LsfDocument.Read(edited.Require("Globals.lsf").Uncompressed)).VerifyChecksum();
    }

    [Fact, Trait("Category", "Core")]
    public void Forest_v2_item_adds_match_the_v8_save_structure()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;

        AssertItemAddMatchesV8(lsv, "potion", "/tmp/v8-baseline/potion.lsv", new[]
        {
            ("OBJ_Potion_Healing_Supreme", "7d78f227-e8d4-486d-8121-25cf0bee751d", "Potion of Supreme Healing")
        });
        AssertItemAddMatchesV8(lsv, "ten", "/tmp/v8-baseline/ten.lsv", new[]
        {
            ("UNI_ARM_Sarevok_Horned_Helmet", "139b28dc-7db0-40b2-a383-3a4ce4c09812", "Sarevok's Horned Helmet"),
            ("MAG_PHB_CloakOfProtection_Cloak", "602f62dd-0fba-4438-ad68-b846f17ac538", "Cloak of Protection"),
            ("MAG_MeleeDebuff_AttackDebuff1_OnDamage_ScaleMail", "5427c806-5565-421f-a00f-a8282a9f504f", "Adamantine Scale Mail"),
            ("MAG_BG_OfTheMasters_Legacy_Gauntlet", "c9ea7679-d30a-481f-b45b-c0427d569ec7", "Legacy of the Masters"),
            ("MAG_Infernal_Metal_Boots", "bc82f909-ade5-4ada-9b94-cec7ca1d4a68", "Helldusk Boots"),
            ("MAG_ofGreaterHealth_Amulet", "5ed63342-30c9-456d-9a57-a88c8596c0c9", "Amulet of Greater Health"),
            ("MAG_Critical_CriticalExecution_Ring", "2f2d4bf3-6a14-43f5-81fe-e14aa9871215", "Killer's Sweetheart"),
            ("MAG_RiskyAttack_Ring", "6fa51fb6-0c99-4e2e-bf3c-f4fe18fd64a7", "Risky Ring"),
            ("MAG_Giantslayer_Greatsword", "7219fca3-5f41-43a0-8253-f4c09d8b6308", "Balduran's Giantslayer"),
            ("MAG_WYR_Hellrider_Longbow", "75c90d55-c262-446d-937c-8adbef1e3e93", "Hellrider Longbow")
        });
    }

    private static void AssertItemAddMatchesV8(string lsv, string label, string baseline, (string Stats, string Template, string Name)[] items)
    {
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest - 3h 19m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest - 3h 19m.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var karlach = loaded.Characters.Single(c => c.DisplayName == "Karlach");
        string? game = Directory.Exists("/tmp/forest-build/game") ? "/tmp/forest-build/game" : null;
        var result = service.Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = karlach.EntityId,
                    AddedItems = items.Select(item => new ItemAddition
                    {
                        Stats = item.Stats,
                        Template = item.Template,
                        DisplayName = item.Name,
                        Amount = 1
                    }).ToList()
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.True(Directory.Exists(result.BackupFolder));
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var edited = service.Load(written);
        var editedKarlach = edited.Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal(karlach.CarriedItems.Count + items.Length, editedKarlach.CarriedItems.Count);
        foreach (var item in items)
            Assert.Contains(editedKarlach.CarriedItems, name => name == item.Name || name == item.Stats);
        foreach (var person in loaded.Characters.Where(c => c.DisplayName != "Karlach"))
        {
            var after = edited.Characters.Single(c => c.DisplayName == person.DisplayName);
            Assert.Equal(person.CarriedItems.OrderBy(x => x), after.CarriedItems.OrderBy(x => x));
        }

        var blob = ReadBlob(written);
        blob.VerifyGameLayout();
        blob.VerifyChecksum();
        InventoryGuard.Validate(blob);

        if (!File.Exists(baseline)) return;
        AssertSameStructure(label, baseline, written);
    }

    private static void AssertSameStructure(string label, string baseline, string written)
    {
        var left = new SaveService().Load(baseline);
        var right = new SaveService().Load(written);
        var leftBlob = ReadBlob(baseline);
        var rightBlob = ReadBlob(written);
        var leftDoc = ReadGlobals(baseline);
        var rightDoc = ReadGlobals(written);
        Assert.Equal(leftDoc.Nodes.Count, rightDoc.Nodes.Count);
        Assert.Equal(leftDoc.Attributes.Count, rightDoc.Attributes.Count);
        Assert.Equal(leftDoc.Nodes.Select(n => n.Name + "|" + n.ParentIndex), rightDoc.Nodes.Select(n => n.Name + "|" + n.ParentIndex));
        Assert.Equal(leftBlob.Entities.Count, rightBlob.Entities.Count);
        // A copied item now keeps its own display-name rows and translated-string
        // handles, and a new icon is a row of the icon table. The v8 saves shared
        // the donor display rows, so those three tables can be longer.
        static string StructureKey(NewAgeTable table) =>
            table.Name is "game.display_names.v0.DisplayNameTS" or "core.v0.TranslatedString" or "game.icons.v1.Icon"
                ? table.Name + "|" + table.RowLength
                : table.Name + "|" + table.RowCount + "|" + table.RowLength;
        Assert.Equal(leftBlob.Tables.Select(StructureKey), rightBlob.Tables.Select(StructureKey));
        foreach (var name in new[] { "game.display_names.v0.DisplayNameTS", "core.v0.TranslatedString", "game.icons.v1.Icon" })
        {
            if (!leftBlob.ByName.TryGetValue(name, out var leftTable) || !rightBlob.ByName.TryGetValue(name, out var rightTable))
                continue;
            Assert.True(rightTable.RowCount >= leftTable.RowCount);
        }
        foreach (var person in left.Characters)
        {
            var other = right.Characters.Single(c => c.DisplayName == person.DisplayName);
            Assert.Equal(person.CarriedItems.OrderBy(x => x), other.CarriedItems.OrderBy(x => x));
            Assert.Equal(person.Level, other.Level);
            Assert.Equal(person.Experience, other.Experience);
        }
        _ = label;
    }

    private static int MemberSlot(NewAgeBlob blob, string itemId)
    {
        int entity = blob.EntityIndex[itemId];
        int row = blob.OwnerRow("game.inventory.v0.MemberComponent", entity);
        var member = blob.ReadData(blob.ReadU64("game.inventory.v0.MemberComponent", row, 0), 16);
        return BitConverter.ToInt32(member.Slice(8, 4));
    }

    private static void AssertOwnerIndexesMatch(NewAgeBlob blob)
    {
        foreach (var table in blob.Tables)
        {
            if (table.Owners == null) continue;
            foreach (int owner in table.Owners)
                Assert.InRange(owner, 0, blob.Entities.Count - 1);
        }
    }

    private static string? FindForestSave()
    {
        var lsv = Environment.GetEnvironmentVariable("BG3_FOREST_SAVE");
        if (!string.IsNullOrWhiteSpace(lsv) && File.Exists(lsv)) return lsv;
        const string fallback = "/tmp/forest/forest-3h19m.lsv";
        return File.Exists(fallback) ? fallback : null;
    }

    private static string? FindForestV2Save()
    {
        var lsv = Environment.GetEnvironmentVariable("BG3_FOREST_V2_SAVE");
        if (!string.IsNullOrWhiteSpace(lsv) && File.Exists(lsv)) return lsv;
        foreach (var candidate in new[]
        {
            "/tmp/forest-v2b/forest-3h19m-v2.lsv",
            "/tmp/forest-v2/forest-3h19m-v2.lsv"
        })
        {
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static void AssertCopiedFromKind(string editedPath, string stats, string kind, string mustNotHave)
    {
        var package = LspkPackage.Read(editedPath);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var added = ItemAdder.ReadFactoryItems(globals).Single(i => i.Stats == stats);
        int entity = blob.EntityIndex[added.EntityId];
        Assert.False(blob.TryOwnerRow(mustNotHave, entity, out _));
        Assert.True(blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _));
        string icon = ReadIcon(blob, entity);
        Assert.Equal(kind, ItemKind.Of(stats, "", "", icon == "Item_Editor_Test_Cloak" ? "" : icon));
    }

    private static string ReadIcon(NewAgeBlob blob, int entity)
    {
        int row = blob.OwnerRow("game.icons.v2.Component", entity);
        var data = blob.Row("game.icons.v2.Component", row);
        ulong begin = BitConverter.ToUInt64(data.Slice(0, 8));
        var record = blob.ReadData(begin, 12);
        uint length = BitConverter.ToUInt32(record.Slice(8, 4));
        var text = blob.ReadData(BitConverter.ToUInt64(record.Slice(0, 8)), (int)length);
        int end = text.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? text : text.Slice(0, end));
    }

    private static string FactoryText(LsfDocument globals, string entityId)
    {
        var factory = globals.Nodes.First(n => n.Name == "ItemFactory");
        var creators = factory.Children.First(c => c.Name == "Creators").Children.Where(c => c.Name == "Creator").ToList();
        var items = factory.Children.First(c => c.Name == "Items").Children.Where(c => c.Name == "Item").ToList();
        for (int i = 0; i < creators.Count; i++)
        {
            var entity = globals.FindAttribute(creators[i], "Entity");
            if (entity == null || new LarianGuid(entity.Value).ToText() != entityId) continue;
            return CollectText(items[i]);
        }
        return "";
    }

    private static string CollectText(LsfNode node)
    {
        var parts = node.Attributes.Select(a => Encoding.UTF8.GetString(a.Value).TrimEnd('\0'));
        return string.Join("\n", parts.Concat(node.Children.Select(CollectText)));
    }

    private static List<ItemAddition> ThirtyItemsWithDuplicates()
    {
        var templates = new (string Stats, string Template, string Name, int Amount)[]
        {
            ("ARM_Editor_Test_Helldusk", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0101", "Editor Test Helldusk", 2),
            ("ARM_Editor_Test_Balduran", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0102", "Editor Test Balduran", 2),
            ("ARM_Editor_Test_Cloak", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0103", "Editor Test Cloak", 3),
            ("ARM_Editor_Test_Boots", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0104", "Editor Test Boots", 3),
            ("ARM_Editor_Test_Shield", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0105", "Editor Test Shield", 3),
            ("WPN_Editor_Test_Hammer", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0106", "Editor Test Hammer", 3),
            ("ARM_Editor_Test_Gloves", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0107", "Editor Test Gloves", 3),
            ("ARM_Editor_Test_Ring", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0108", "Editor Test Ring", 3),
            ("ARM_Editor_Test_Amulet", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0109", "Editor Test Amulet", 3),
            ("ARM_Editor_Test_Body", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0110", "Editor Test Body", 5)
        };
        return templates.Select(t => new ItemAddition
        {
            Stats = t.Stats,
            Template = t.Template,
            DisplayName = t.Name,
            Amount = t.Amount
        }).ToList();
    }

    private static void WriteSyntheticGame(string gameFolder, bool cloak = false, bool wings = false, bool many = false, bool weapons = false, bool gloves = false)
    {
        string data = Path.Combine(gameFolder, "Data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "Honour.pak"), "this is not a package");

        string statsPath = Path.Combine(dirSafe(data), "Weapon.txt");
        File.WriteAllText(statsPath, """
            new entry "WPN_Editor_Test_Base"
            type "Weapon"
            data "Rarity" "Common"
            data "MaxStackAmount" "1"

            new entry "WPN_Editor_Test_Blade"
            type "Weapon"
            using "WPN_Editor_Test_Base"
            data "Rarity" "Rare"
            """);
        if (cloak)
        {
            File.AppendAllText(statsPath, """

            new entry "ARM_Editor_Test_Cloak"
            type "Armor"
            data "Slot" "Cloak"
            data "Rarity" "Rare"
            """);
        }
        if (gloves)
        {
            File.AppendAllText(statsPath, """

            new entry "ARM_Editor_Test_Gloves"
            type "Armor"
            data "Slot" "Gloves"
            data "Rarity" "Rare"
            """);
        }
        if (wings)
        {
            File.AppendAllText(statsPath, """

            new entry "ARM_Editor_Test_Wings"
            type "Armor"
            data "Slot" "Wings"
            data "Rarity" "Rare"
            """);
        }
        if (many)
        {
            File.AppendAllText(statsPath, """

            new entry "ARM_Editor_Test_Helldusk"
            type "Armor"
            data "Slot" "Breast"
            data "Rarity" "Legendary"

            new entry "ARM_Editor_Test_Balduran"
            type "Armor"
            data "Slot" "Helmet"
            data "Rarity" "Legendary"

            new entry "ARM_Editor_Test_Cloak"
            type "Armor"
            data "Slot" "Cloak"
            data "Rarity" "Rare"

            new entry "ARM_Editor_Test_Boots"
            type "Armor"
            data "Slot" "Boots"
            data "Rarity" "Rare"

            new entry "ARM_Editor_Test_Shield"
            type "Armor"
            data "Slot" "Shield"
            data "Rarity" "Rare"

            new entry "WPN_Editor_Test_Hammer"
            type "Weapon"
            data "Rarity" "Rare"

            new entry "ARM_Editor_Test_Gloves"
            type "Armor"
            data "Slot" "Gloves"
            data "Rarity" "Rare"

            new entry "ARM_Editor_Test_Ring"
            type "Armor"
            data "Slot" "Ring"
            data "Rarity" "Rare"

            new entry "ARM_Editor_Test_Amulet"
            type "Armor"
            data "Slot" "Amulet"
            data "Rarity" "Rare"

            new entry "ARM_Editor_Test_Body"
            type "Armor"
            data "Slot" "Breast"
            data "Rarity" "Rare"
            """);
        }
        if (weapons)
        {
            File.AppendAllText(statsPath, """

            new entry "MAG_Giantslayer_Greatsword"
            type "Weapon"
            data "Slot" "Melee Main Weapon"
            data "Rarity" "Legendary"

            new entry "MAG_WYR_Hellrider_Longbow"
            type "Weapon"
            data "Slot" "Ranged Main Weapon"
            data "Rarity" "Uncommon"

            new entry "CRE_BloodOfLathander"
            type "Weapon"
            data "Slot" "Melee Main Weapon"
            data "Rarity" "Legendary"
            """);
        }

        string lsfPath = Path.Combine(data, "_merged.lsf");
        WriteRootTemplates(lsfPath, cloak, wings, many, weapons, gloves);

        var build = new LSLib.LS.PackageBuildData
        {
            Version = LSLib.LS.Enums.PackageVersion.V18,
            Compression = LSLib.LS.CompressionMethod.LZ4
        };
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(statsPath, "Public/Shared/Stats/Generated/Data/Weapon.txt"));
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(lsfPath, "Public/Shared/RootTemplates/_merged.lsf"));
        using var writer = LSLib.LS.PackageWriterFactory.Create(build, Path.Combine(data, "Shared.pak"));
        writer.Write();
    }

    private static string dirSafe(string data)
    {
        string folder = Path.Combine(data, "src");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void WriteRootTemplates(string path, bool cloak = false, bool wings = false, bool many = false, bool weapons = false, bool gloves = false)
    {
        var resource = new LSLib.LS.Resource();
        resource.Metadata.MajorVersion = 4;
        resource.Metadata.MinorVersion = 1;
        var region = new LSLib.LS.Region { Name = "Templates", RegionName = "Templates" };
        var parent = TemplateNode("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0000", "", "WPN_Editor_Test_Base", "hEditorTestBase", "");
        var child = TemplateNode("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0001", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0000", "WPN_Editor_Test_Blade", "hEditorTestBlade", "");
        parent.Parent = region;
        child.Parent = region;
        region.AppendChild(parent);
        region.AppendChild(child);
        if (cloak)
        {
            var cloakNode = TemplateNode("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0002", "", "ARM_Editor_Test_Cloak", "hEditorTestCloak", "Item_Editor_Test_Cloak");
            cloakNode.Parent = region;
            region.AppendChild(cloakNode);
        }
        if (gloves)
        {
            var glovesNode = TemplateNode("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0004", "", "ARM_Editor_Test_Gloves", "hEditorTestGloves", "Item_Editor_Test_Gloves");
            glovesNode.Parent = region;
            region.AppendChild(glovesNode);
        }
        if (wings)
        {
            var wingsNode = TemplateNode("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0003", "", "ARM_Editor_Test_Wings", "hEditorTestWings", "");
            wingsNode.Parent = region;
            region.AppendChild(wingsNode);
        }
        if (many)
        {
            foreach (var item in new[]
            {
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0101", "ARM_Editor_Test_Helldusk", "hEditorTestHelldusk"),
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0102", "ARM_Editor_Test_Balduran", "hEditorTestBalduran"),
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0103", "ARM_Editor_Test_Cloak", "hEditorTestCloak"),
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0104", "ARM_Editor_Test_Boots", "hEditorTestBoots"),
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0105", "ARM_Editor_Test_Shield", "hEditorTestShield"),
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0106", "WPN_Editor_Test_Hammer", "hEditorTestHammer"),
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0107", "ARM_Editor_Test_Gloves", "hEditorTestGloves"),
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0108", "ARM_Editor_Test_Ring", "hEditorTestRing"),
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0109", "ARM_Editor_Test_Amulet", "hEditorTestAmulet"),
                ("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0110", "ARM_Editor_Test_Body", "hEditorTestBody")
            })
            {
                var node = TemplateNode(item.Item1, "", item.Item2, item.Item3, "Item_" + item.Item2);
                node.Parent = region;
                region.AppendChild(node);
            }
        }
        if (weapons)
        {
            foreach (var item in new[]
            {
                ("7219fca3-5f41-43a0-8253-f4c09d8b6308", "MAG_Giantslayer_Greatsword", "hGiantslayer", "Item_MAG_Giantslayer_Greatsword"),
                ("75c90d55-c262-446d-937c-8adbef1e3e93", "MAG_WYR_Hellrider_Longbow", "hHellrider", "Item_WPN_HUM_Longbow_A_1"),
                ("7b961f08-46c1-46b1-99bc-c59283831a0b", "CRE_BloodOfLathander", "hBloodOfLathander", "Item_WPN_HUM_Sun_Mace_A")
            })
            {
                var node = TemplateNode(item.Item1, "", item.Item2, item.Item3, item.Item4);
                node.Parent = region;
                region.AppendChild(node);
            }
        }
        resource.Regions["Templates"] = region;

        using var output = File.Create(path);
        var writer = new LSLib.LS.LSFWriter(output)
        {
            Version = LSLib.LS.Enums.LSFVersion.VerBG3Patch3,
            MetadataFormat = LSLib.LS.LSFMetadataFormat.None2,
            Compression = LSLib.LS.CompressionMethod.None
        };
        writer.Write(resource);
    }

    private static LSLib.LS.Node TemplateNode(string mapKey, string parent, string stats, string handle, string icon)
    {
        var node = new LSLib.LS.Node { Name = "GameObjects" };
        node.Attributes["MapKey"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = mapKey };
        node.Attributes["Type"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = "item" };
        node.Attributes["CanBePickedUp"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.Bool) { Value = true };
        if (!string.IsNullOrWhiteSpace(parent))
            node.Attributes["ParentTemplateId"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = parent };
        if (!string.IsNullOrWhiteSpace(stats))
            node.Attributes["Stats"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = stats };
        node.Attributes["DisplayName"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.TranslatedString)
        {
            Value = new LSLib.LS.TranslatedString
            {
                Handle = handle,
                Value = handle switch
                {
                    "hEditorTestBlade" => "Editor Test Blade",
                    "hEditorTestCloak" => "Editor Test Cloak",
                    "hEditorTestWings" => "Editor Test Wings",
                    _ => "Editor Test Base"
                }
            }
        };
        if (!string.IsNullOrWhiteSpace(icon))
            node.Attributes["Icon"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = icon };
        return node;
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_a_game_item_leaves_other_inventory_slots_unchanged()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteSyntheticGame(game, cloak: true);
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var hero = new SaveService().Load(copy).Characters.Single(c => c.InParty);
        var before = ReadInventoryKeys(copy);

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition
                        {
                            Stats = "ARM_Editor_Test_Cloak",
                            Template = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0002",
                            DisplayName = "Editor Test Cloak",
                            Amount = 1
                        }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var after = ReadInventoryKeys(editedPath);
        foreach (var pair in before)
        {
            Assert.True(after.ContainsKey(pair.Key));
            if (pair.Key == HeroPack(copy, hero.EntityId)) continue;
            Assert.Equal(pair.Value, after[pair.Key]);
        }
        InventoryGuard.Validate(ReadBlob(editedPath));
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_thirty_items_with_duplicate_templates_gives_each_copy_its_own_slot_and_id()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteSyntheticGame(game, many: true);
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var beforeHash = SHA256.HashData(File.ReadAllBytes(copy));
        var hero = new SaveService().Load(copy).Characters.Single(c => c.InParty);
        var beforeKeys = ReadInventoryKeys(copy);
        var beforeItems = ItemAdder.ReadFactoryItems(ReadGlobals(copy)).Select(i => i.EntityId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string pack = HeroPack(copy, hero.EntityId);
        var originalSlots = ReadPackSlots(copy, pack);

        var additions = ThirtyItemsWithDuplicates();
        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = additions
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.True(result.SkippedItems.Count == 0, string.Join("; ", result.SkippedItems.Select(s => s.DisplayName + " | " + s.Stats + " | " + s.Detail)));
        Assert.Equal(beforeHash, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var globals = ReadGlobals(editedPath);
        var blob = NewAgeBlob.FromGlobals(globals);
        InventoryGuard.Validate(blob);
        blob.VerifyChecksum();

        var added = ItemAdder.ReadFactoryItems(globals)
            .Where(i => !beforeItems.Contains(i.EntityId))
            .ToList();
        Assert.Equal(30, added.Count);
        Assert.Equal(30, added.Select(i => i.EntityId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(2, added.Count(i => i.Stats == "ARM_Editor_Test_Helldusk"));
        Assert.Equal(2, added.Count(i => i.Stats == "ARM_Editor_Test_Balduran"));
        Assert.Equal(2, added.Count(i => i.Template == "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0101"));
        Assert.Equal(2, added.Count(i => i.Template == "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0102"));
        var creators = ReadCreatorUuids(globals, added.Select(i => i.EntityId));
        Assert.Equal(30, creators.Count);
        Assert.Equal(30, creators.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var afterSlots = ReadPackSlots(editedPath, pack);
        Assert.Equal(originalSlots.Count + 30, afterSlots.Count);
        Assert.Equal(afterSlots.Count, afterSlots.Select(s => s.Slot).Distinct().Count());
        Assert.Equal(afterSlots.Count, afterSlots.Select(s => s.Item).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var original in originalSlots)
            Assert.Contains(afterSlots, s => s.Slot == original.Slot && s.Item.Equals(original.Item, StringComparison.OrdinalIgnoreCase));
        foreach (var item in added)
        {
            Assert.Contains(afterSlots, s => s.Item.Equals(item.EntityId, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(originalSlots, s => s.Item.Equals(item.EntityId, StringComparison.OrdinalIgnoreCase));
        }

        var afterKeys = ReadInventoryKeys(editedPath);
        foreach (var pair in beforeKeys)
        {
            Assert.True(afterKeys.ContainsKey(pair.Key));
            if (pair.Key == pack) continue;
            Assert.Equal(pair.Value, afterKeys[pair.Key]);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Removing_starting_items_clears_the_pack_and_leaves_no_reference()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var hero = new SaveService().Load(copy).Characters.Single(c => c.InParty);
        var starting = ItemRemover.StartingItemNames(ReadGlobals(copy), ReadBlob(copy), hero.EntityId);
        Assert.Contains("OBJ_Potion_Healing", starting);
        Assert.Contains("WPN_Warhammer", starting);
        Assert.Contains("OBJ_Camp_Pack", starting);

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, RemoveStartingItems = true } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var globals = ReadGlobals(editedPath);
        var blob = NewAgeBlob.FromGlobals(globals);
        InventoryGuard.Validate(blob);
        blob.VerifyEntityLayout();
        Assert.Empty(ItemRemover.StartingItemNames(globals, blob, hero.EntityId));
        var again = new SaveService().Load(editedPath).Characters.Single(c => c.EntityId == hero.EntityId);
        Assert.Empty(again.CarriedItems);
        Assert.DoesNotContain(ItemAdder.ReadFactoryItems(globals), item => starting.Contains(item.Stats) && again.CarriedItems.Contains(item.Stats));
    }

    [Fact, Trait("Category", "Core")]
    public void Game_spawn_save_keeps_the_entity_list_inside_the_identifier_table()
    {
        const string after = "/tmp/se-compare/after-se-spawn-0h21m.lsv";
        if (!File.Exists(after)) return;

        var blob = ReadBlob(after);
        blob.VerifyEntityLayout();
        blob.VerifyGameLayout();
        InventoryGuard.Validate(blob);
        const string beforePath = "/tmp/se-compare/before-base20-223653.lsv";
        if (File.Exists(beforePath))
        {
            var before = ReadBlob(beforePath);
            before.VerifyGameLayout();
            var packed = new NewAgeBlob(before.Bytes);
            packed.PackToGameLayout();
            Assert.Equal(before.Bytes, packed.Bytes);
        }
        var packSword = ItemAdder.ReadFactoryItems(ReadGlobals(after))
            .Single(item => item.EntityId == "0d2d31ef-02cb-c658-cd11-99a61cecc161");
        Assert.Equal("MAG_Giantslayer_Greatsword", packSword.Stats);
        Assert.NotNull(blob.FindReference(LarianGuid.Parse(packSword.EntityId)));
    }

    [Fact, Trait("Category", "Core")]
    public void Added_and_removed_items_keep_the_game_identifier_layout()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv, copy);
        var hero = new SaveService().Load(copy).Characters.Single(c => c.InParty);

        var added = new SaveService().Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new() { new ItemAddition { Stats = "WPN_Longsword_1", DisplayName = "Longsword +1", Amount = 1 } }
                }
            }
        }, Path.Combine(dir.Path, "backups-add"), Path.Combine(dir.Path, "story-add"));
        var addedBlob = ReadBlob(Path.Combine(added.NewSaveFolder, added.NewSaveName + ".lsv"));
        addedBlob.VerifyEntityLayout();
        addedBlob.VerifyGameLayout();
        InventoryGuard.Validate(addedBlob);
        Assert.Equal(40, addedBlob.Require("core.v0.EntityId").Start - NewAgeBlob.HeaderLength);

        var removed = new SaveService().Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, RemoveStartingItems = true } }
        }, Path.Combine(dir.Path, "backups-remove"), Path.Combine(dir.Path, "story-remove"));
        var removedBlob = ReadBlob(Path.Combine(removed.NewSaveFolder, removed.NewSaveName + ".lsv"));
        removedBlob.VerifyEntityLayout();
        removedBlob.VerifyGameLayout();
        InventoryGuard.Validate(removedBlob);
        Assert.Equal(40, removedBlob.Require("core.v0.EntityId").Start - NewAgeBlob.HeaderLength);
    }

    [Fact, Trait("Category", "Core")]
    public void Invalid_edits_are_refused_before_anything_is_written()
    {
        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "story", "Hero__Camp");
        Directory.CreateDirectory(source);
        var lsv = SyntheticSave.Write(source, zlib: false, fileName: "Camp.lsv");
        var before = Snapshot(source);
        var hero = new SaveService().Load(lsv).Characters[0];

        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Export(lsv, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, Level = 1 } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));

        Assert.Contains("will not lower", error.Message);
        Assert.Equal(before, Snapshot(source));
        Assert.False(Directory.Exists(Path.Combine(dir.Path, "backups")));
    }

    private static LsfDocument ReadGlobals(string path) =>
        LsfDocument.Read(LspkPackage.Read(path).Require("Globals.lsf").Uncompressed);

    private static NewAgeBlob ReadBlob(string path) => NewAgeBlob.FromGlobals(ReadGlobals(path));

    private static Dictionary<string, string> ReadInventoryKeys(string path) => InventoryGuard.SnapshotKeys(ReadBlob(path));

    private static List<(int Slot, string Item)> ReadPackSlots(string path, string packId)
    {
        var blob = ReadBlob(path);
        int inventory = blob.EntityIndex[packId];
        int row = blob.OwnerRow("game.inventory.v1.ContainerComponent", inventory);
        var container = blob.Row("game.inventory.v1.ContainerComponent", row);
        ulong keysBegin = BitConverter.ToUInt64(container.Slice(0, 8));
        ulong keysEnd = BitConverter.ToUInt64(container.Slice(8, 8));
        ulong valuesBegin = BitConverter.ToUInt64(container.Slice(16, 8));
        int count = (int)((keysEnd - keysBegin) / 2);
        var keys = blob.ReadData(keysBegin, count * 2);
        var values = blob.ReadData(valuesBegin, count * 8);
        var slots = new List<(int Slot, string Item)>();
        for (int i = 0; i < count; i++)
        {
            var slot = blob.ReadData(BitConverter.ToUInt64(values.Slice(i * 8, 8)), 16);
            string item = new LarianGuid(blob.ReadData(BitConverter.ToUInt64(slot.Slice(0, 8)), 16).ToArray()).ToText();
            slots.Add((BitConverter.ToUInt16(keys.Slice(i * 2, 2)), item));
        }
        return slots;
    }

    private static List<string> ReadCreatorUuids(LsfDocument globals, IEnumerable<string> entityIds)
    {
        var wanted = entityIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var factory = globals.Nodes.First(n => n.Name == "ItemFactory");
        var creators = factory.Children.First(c => c.Name == "Creators").Children.Where(c => c.Name == "Creator");
        var found = new List<string>();
        foreach (var creator in creators)
        {
            var entity = globals.FindAttribute(creator, "Entity");
            if (entity is not { Value.Length: 16 }) continue;
            string id = new LarianGuid(entity.Value).ToText();
            if (!wanted.Contains(id)) continue;
            var uuid = globals.FindAttribute(creator, "UUID");
            if (uuid is { Value.Length: 16 }) found.Add(new LarianGuid(uuid.Value).ToText());
        }
        return found;
    }

    private static string HeroPack(string path, string heroId)
    {
        var blob = ReadBlob(path);
        int hero = blob.EntityIndex[heroId];
        int row = blob.OwnerRow("game.inventory.v0.OwnerComponent", hero);
        ulong main = blob.ReadU64("game.inventory.v0.OwnerComponent", row, 16);
        return new LarianGuid(blob.ReadData(main, 16).ToArray()).ToText();
    }

    private static Dictionary<string, byte[]> Snapshot(string folder) =>
        Directory.GetFiles(folder).ToDictionary(f => Path.GetFileName(f)!, f => SHA256.HashData(File.ReadAllBytes(f)));
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bg3edit-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { }
    }
}
