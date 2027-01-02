using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class FeatAndSlotTests
{
    [Fact, Trait("Category", "Core")]
    public void Forest_v2_lists_known_feats_and_spell_slots()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;

        var loaded = new SaveService().Load(lsv);
        var tav = loaded.Characters.Single(c => c.DisplayName == "Tav Test");
        var karlach = loaded.Characters.Single(c => c.DisplayName == "Karlach");
        var laezel = loaded.Characters.Single(c => c.DisplayName == "Lae'zel");
        var wyll = loaded.Characters.Single(c => c.DisplayName == "Wyll");
        var shadowheart = loaded.Characters.Single(c => c.DisplayName == "Shadowheart");

        Assert.Contains(tav.Feats, f => f.Id == "c09815f7-282b-4ccf-bd89-a51caa1b550f" && f.CharacterLevel == 4 && f.Name == "Great Weapon Master");
        Assert.Contains(tav.Feats, f => f.Id == "f57bd72c-be64-4855-9e3a-bb7d7665e656" && f.CharacterLevel == 8 && f.Name == "Alert");
        Assert.Empty(karlach.Feats);
        Assert.Equal(0, karlach.FreeFeatSlots);
        Assert.Contains(laezel.Feats, f => f.Id == "f57bd72c-be64-4855-9e3a-bb7d7665e656" && f.CharacterLevel == 12 && f.Name == "Alert");
        AssertNoRawFeatIds(loaded);

        AssertSlot(tav, ActionResourceStore.SpellSlotId, 1, 4, 4);
        AssertSlot(tav, ActionResourceStore.SpellSlotId, 2, 3, 3);
        AssertSlot(tav, ActionResourceStore.SpellSlotId, 3, 2, 2);
        AssertSlot(tav, ActionResourceStore.WarlockSlotId, 1, 2, 2);
        Assert.DoesNotContain(karlach.Resources, r => r.IsSpellSlot || r.IsPactSlot);
        AssertSlot(wyll, ActionResourceStore.WarlockSlotId, 1, 1, 1);
        AssertSlot(shadowheart, ActionResourceStore.SpellSlotId, 6, 1, 1);
        foreach (var character in loaded.Characters)
        {
            foreach (var resource in character.Resources)
                Assert.False(FeatNames.LooksLikeGuid(resource.Name), character.DisplayName + " showed a resource id.");
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Tav_test_and_the_script_extender_pair_have_no_feats_or_spell_slots()
    {
        foreach (var path in new[]
        {
            SampleSaves.FindNautiloidSave(),
            File.Exists("/tmp/se-compare/before-base20-223653.lsv") ? "/tmp/se-compare/before-base20-223653.lsv" : null,
            File.Exists("/tmp/se-compare/after-se-spawn-0h21m.lsv") ? "/tmp/se-compare/after-se-spawn-0h21m.lsv" : null
        })
        {
            if (path == null) continue;
            var tav = new SaveService().Load(path).Characters.Single(c => c.DisplayName == "Tav Test");
            Assert.Empty(tav.Feats);
            Assert.DoesNotContain(tav.Resources, r => r.IsSpellSlot || r.IsPactSlot);
            Assert.NotEmpty(tav.Resources);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Spell_slot_edit_writes_a_new_save_and_leaves_the_original_alone()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest - 3h 19m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest - 3h 19m.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var tav = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Tav Test");

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = tav.EntityId,
                    ResourceEdits =
                    {
                        new ResourceEdit { ResourceId = "SpellSlot", Level = 1, Current = 3, Max = 4 }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.True(Directory.Exists(result.BackupFolder));
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var again = new SaveService().Load(written).Characters.Single(c => c.DisplayName == "Tav Test");
        AssertSlot(again, ActionResourceStore.SpellSlotId, 1, 3, 4);
        AssertSlot(again, ActionResourceStore.SpellSlotId, 2, 3, 3);
        var blob = ReadBlob(written);
        blob.VerifyChecksum();
        Assert.Equal(blob.Require(ActionResourceStore.Table).RowCount, ReadBlob(copy).Require(ActionResourceStore.Table).RowCount);
    }

    [Fact, Trait("Category", "Core")]
    public void Karlach_feat_add_is_refused_because_she_has_no_empty_feat_choice()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;

        using var dir = new TempDir();
        var game = WriteFeatGame(dir.Path);
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest - 3h 19m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest - 3h 19m.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var karlach = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Karlach");

        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit { EntityId = karlach.EntityId, AddedFeats = { "Alert" } }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));

        Assert.Contains("no empty feat choice", error.Message);
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.False(Directory.Exists(Path.Combine(dir.Path, "story", "Tav__Forest - 3h 19m - Edited 1")));
    }

    [Fact, Trait("Category", "Core")]
    public void A_feat_can_be_written_into_an_empty_feat_choice_on_both_level_up_records()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;

        using var dir = new TempDir();
        var game = WriteFeatGame(dir.Path);
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest - 3h 19m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest - 3h 19m.lsv");
        File.Copy(lsv, copy);
        ClearFeat(copy, "Lae'zel", 12);

        var laezel = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Lae'zel");
        Assert.DoesNotContain(laezel.Feats, f => f.CharacterLevel == 12);
        Assert.Equal(1, laezel.FreeFeatSlots);

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit { EntityId = laezel.EntityId, AddedFeats = { "Alert" } }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var again = new SaveService().Load(written).Characters.Single(c => c.DisplayName == "Lae'zel");
        Assert.Contains(again.Feats, f => f.Id == "f57bd72c-be64-4855-9e3a-bb7d7665e656" && f.CharacterLevel == 12);
        AssertBothFeatCopies(written, again.EntityIndex, 12, "f57bd72c-be64-4855-9e3a-bb7d7665e656");
        ReadBlob(written).VerifyChecksum();
    }

    [Fact, Trait("Category", "Core")]
    public void A_feat_that_needs_an_extra_choice_is_refused()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;

        using var dir = new TempDir();
        var game = WriteFeatGame(dir.Path);
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest - 3h 19m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest - 3h 19m.lsv");
        File.Copy(lsv, copy);
        ClearFeat(copy, "Lae'zel", 12);
        var laezel = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Lae'zel");

        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit { EntityId = laezel.EntityId, AddedFeats = { "Ability Improvement" } }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));

        Assert.Contains("extra choice", error.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void A_missing_spell_slot_level_is_refused()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Forest - 3h 19m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Forest - 3h 19m.lsv");
        File.Copy(lsv, copy);
        var karlach = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Karlach");

        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = karlach.EntityId,
                    ResourceEdits = { new ResourceEdit { ResourceId = "SpellSlot", Level = 1, Current = 1, Max = 1 } }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));

        Assert.Contains("will not add a new slot level", error.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void Feat_catalog_reads_names_and_descriptions_from_game_packages()
    {
        using var dir = new TempDir();
        var game = WriteFeatGame(dir.Path);
        GameFeatCatalog.ForgetMemoryCache();
        var catalog = GameFeatCatalog.Read(game);
        var alert = catalog.Find("Alert");
        Assert.NotNull(alert);
        Assert.Equal("Alert", alert!.DisplayName);
        Assert.Contains("initiative", alert.Description, StringComparison.OrdinalIgnoreCase);
        Assert.True(alert.CanAdd);
        var improvement = catalog.Find("AbilityScoreIncrease");
        Assert.NotNull(improvement);
        Assert.False(improvement!.CanAdd);
        Assert.Equal("Spell slots", catalog.ResourceName(ActionResourceStore.SpellSlotId));
        Assert.Equal("Channel Divinity", catalog.ResourceName("028304ef-e4b7-4dfb-a7ec-cd87865cdb16"));
        Assert.Equal("Lay on Hands Charge(s)", catalog.ResourceName("c2d059f8-7369-4701-9a4c-f85c55d04db3"));
        Assert.True(alert.CanAddBonus);
        Assert.False(improvement.CanAddBonus);
        Assert.Equal("Great Weapon Master", FeatNames.Display("c09815f7-282b-4ccf-bd89-a51caa1b550f", null));
        Assert.Equal("Unknown feat", FeatNames.Display("11111111-2222-3333-4444-555555555555", null));
        Assert.DoesNotContain("11111111-2222-3333-4444-555555555555", FeatNames.Display("11111111-2222-3333-4444-555555555555", catalog));
    }

    [Fact, Trait("Category", "Core")]
    public void Alert_pair_shows_the_console_grant_as_a_bonus_feat()
    {
        var before = FindBeforeAlertSave();
        var after = FindAfterAlertSave();
        if (before == null || after == null) return;

        var beforeKarlach = new SaveService().Load(before).Characters.Single(c => c.DisplayName == "Karlach");
        var afterKarlach = new SaveService().Load(after).Characters.Single(c => c.DisplayName == "Karlach");
        Assert.DoesNotContain(beforeKarlach.BonusFeats, f => f.Name == "Alert");
        Assert.DoesNotContain(beforeKarlach.ScriptPassives, name => name == "Alert");
        Assert.Contains(afterKarlach.ScriptPassives, name => name == "Alert");
        Assert.Contains(afterKarlach.BonusFeats, f => f.Name == "Alert" && f.Bonus);
        Assert.Contains(beforeKarlach.Feats, f => f.Name == "Great Weapon Master" && f.CharacterLevel == 4);
        Assert.Contains(beforeKarlach.Feats, f => f.Name == "Savage Attacker" && f.CharacterLevel == 9);
        Assert.Equal(beforeKarlach.Feats.Select(f => f.Id), afterKarlach.Feats.Select(f => f.Id));
        AssertNoRawFeatIds(new SaveService().Load(before));
        AssertNoRawFeatIds(new SaveService().Load(after));
    }

    [Fact, Trait("Category", "Core")]
    public void Karlach_can_take_Alert_as_a_bonus_feat_on_the_before_alert_save()
    {
        var lsv = FindBeforeAlertSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var game = WriteFeatGame(dir.Path);
        var folder = Path.Combine(dir.Path, "story", "Tav__Underdark - 6h 23m before alert");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Underdark - 6h 23m before alert.lsv");
        File.Copy(lsv, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var karlach = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Karlach");
        var health = ReadHealth(copy, karlach.EntityIndex);

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit { EntityId = karlach.EntityId, AddedBonusFeats = { "Alert" } }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var again = new SaveService().Load(written).Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Contains(again.ScriptPassives, name => name == "Alert");
        Assert.Contains(again.BonusFeats, f => f.Name == "Alert");
        Assert.Contains(again.Feats, f => f.Name == "Great Weapon Master" && f.CharacterLevel == 4);
        Assert.Contains(again.Feats, f => f.Name == "Savage Attacker" && f.CharacterLevel == 9);
        Assert.DoesNotContain(again.Feats, f => f.Id == "f57bd72c-be64-4855-9e3a-bb7d7665e656");
        Assert.Equal(health, ReadHealth(written, again.EntityIndex));
        var blob = ReadBlob(written);
        blob.VerifyChecksum();
        blob.VerifyGameLayout();
        Assert.Contains(ReadScript(written, "Shadowheart"), name => name == "FearOfWolves_Shadowheart");
        AssertNoRawFeatIds(new SaveService().Load(written));
    }

    [Fact, Trait("Category", "Core")]
    public void Karlach_can_take_Tough_as_a_bonus_feat_and_stored_hit_points_stay_put()
    {
        var lsv = FindBeforeAlertSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var game = WriteFeatGame(dir.Path);
        var folder = Path.Combine(dir.Path, "story", "Tav__Underdark - 6h 23m before alert");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Underdark - 6h 23m before alert.lsv");
        File.Copy(lsv, copy);
        var karlach = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Karlach");
        var health = ReadHealth(copy, karlach.EntityIndex);

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit { EntityId = karlach.EntityId, AddedBonusFeats = { "Tough" } }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var again = new SaveService().Load(written).Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Contains(again.ScriptPassives, name => name == "Tough");
        Assert.Contains(again.BonusFeats, f => f.Name == "Tough");
        Assert.Equal(health, ReadHealth(written, again.EntityIndex));
        ReadBlob(written).VerifyGameLayout();
    }

    [Fact, Trait("Category", "Core")]
    public void A_bonus_feat_that_needs_an_extra_choice_is_refused()
    {
        var lsv = FindBeforeAlertSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var game = WriteFeatGame(dir.Path);
        var folder = Path.Combine(dir.Path, "story", "Tav__Underdark - 6h 23m before alert");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Underdark - 6h 23m before alert.lsv");
        File.Copy(lsv, copy);
        var karlach = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Karlach");

        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit { EntityId = karlach.EntityId, AddedBonusFeats = { "Ability Improvement" } }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));

        Assert.Contains("extra choice", error.Message);
        Assert.DoesNotContain("d215b9ad-9753-4d74-8ff9-24bf1dce53d6", error.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void Shadowheart_keeps_her_own_script_passive_when_Alert_is_added_as_a_bonus_feat()
    {
        var lsv = FindBeforeAlertSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        var game = WriteFeatGame(dir.Path);
        var folder = Path.Combine(dir.Path, "story", "Tav__Underdark - 6h 23m before alert");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Underdark - 6h 23m before alert.lsv");
        File.Copy(lsv, copy);
        var shadowheart = new SaveService().Load(copy).Characters.Single(c => c.DisplayName == "Shadowheart");
        Assert.Contains(shadowheart.ScriptPassives, name => name == "FearOfWolves_Shadowheart");

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit { EntityId = shadowheart.EntityId, AddedBonusFeats = { "Alert" } }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var again = new SaveService().Load(written).Characters.Single(c => c.DisplayName == "Shadowheart");
        Assert.Contains(again.ScriptPassives, name => name == "FearOfWolves_Shadowheart");
        Assert.Contains(again.ScriptPassives, name => name == "Alert");
        Assert.Contains(again.BonusFeats, f => f.Name == "Alert");
        ReadBlob(written).VerifyGameLayout();
    }

    private static void AssertNoRawFeatIds(LoadedSave loaded)
    {
        foreach (var character in loaded.Characters)
        {
            foreach (var feat in character.Feats.Concat(character.BonusFeats))
            {
                Assert.False(FeatNames.LooksLikeGuid(feat.Name), character.DisplayName + " showed a feat id.");
                Assert.DoesNotContain(feat.Id, feat.Name, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private static List<string> ReadScript(string lsv, string character)
    {
        var member = new SaveService().Load(lsv).Characters.Single(c => c.DisplayName == character);
        return member.ScriptPassives;
    }

    private static string ReadHealth(string lsv, int entity)
    {
        var blob = ReadBlob(lsv);
        if (!blob.TryOwnerRow("game.stats.v0.HealthComponent", entity, out int row))
            return "";
        return Convert.ToHexString(blob.Row("game.stats.v0.HealthComponent", row));
    }

    private static void AssertSlot(PartyMember member, string resourceId, int level, double current, double max)
    {
        var slot = member.Resources.Single(r => r.ResourceId == resourceId && r.Level == level);
        Assert.Equal(current, slot.Current);
        Assert.Equal(max, slot.Max);
    }

    private static void ClearFeat(string lsv, string character, int characterLevel)
    {
        var loaded = new SaveService().Load(lsv);
        var member = loaded.Characters.Single(c => c.DisplayName == character);
        var package = LspkPackage.Read(lsv);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var root = globals.FindRoot("NewAge")!;
        var attr = globals.FindAttribute(root, "NewAge")!;
        var blob = new NewAgeBlob(attr.Value);
        var levels = FeatProgression.ReadLevels(blob, member.EntityIndex, null);
        var slot = levels.Single(level => level.CharacterLevel == characterLevel);
        var empty = LarianGuid.Parse(FeatProgression.EmptyFeat).Bytes;
        var table = blob.Require(FeatProgression.DataTable);
        empty.CopyTo(blob.Bytes.AsSpan(table.Start + slot.ProgressionDataIndex * table.RowLength + FeatProgression.FeatOffset, 16));
        empty.CopyTo(blob.Bytes.AsSpan(table.Start + slot.CreationDataIndex * table.RowLength + FeatProgression.FeatOffset, 16));
        blob.RefreshChecksum();
        globals.ReplaceScratchBuffer(attr, blob.Bytes);
        package.Replace("Globals.lsf", globals.Write());
        File.WriteAllBytes(lsv, package.Write());
    }

    private static void AssertBothFeatCopies(string lsv, int entity, int characterLevel, string featId)
    {
        var blob = ReadBlob(lsv);
        var levels = FeatProgression.ReadLevels(blob, entity, null);
        var slot = levels.Single(level => level.CharacterLevel == characterLevel);
        Assert.Equal(featId, slot.FeatId);
        var table = blob.Require(FeatProgression.DataTable);
        string progression = new LarianGuid(blob.Bytes.AsSpan(table.Start + slot.ProgressionDataIndex * table.RowLength + FeatProgression.FeatOffset, 16).ToArray()).ToText();
        string creation = new LarianGuid(blob.Bytes.AsSpan(table.Start + slot.CreationDataIndex * table.RowLength + FeatProgression.FeatOffset, 16).ToArray()).ToText();
        Assert.Equal(featId, progression);
        Assert.Equal(featId, creation);
    }

    private static NewAgeBlob ReadBlob(string lsv)
    {
        var package = LspkPackage.Read(lsv);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return NewAgeBlob.FromGlobals(globals);
    }

    private static string WriteFeatGame(string root)
    {
        string game = Path.Combine(root, "game");
        string data = Path.Combine(game, "Data");
        string src = Path.Combine(data, "src");
        Directory.CreateDirectory(src);
        string feats = Path.Combine(src, "Feats.lsx");
        File.WriteAllText(feats, """
            <?xml version="1.0" encoding="UTF-8"?>
            <save>
              <region id="Feats">
                <node id="root">
                  <children>
                    <node id="Feat">
                      <attribute id="Name" type="FixedString" value="Alert"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Alert"/>
                      <attribute id="Description" type="TranslatedString" value="You gain +5 to initiative and cannot be surprised."/>
                      <attribute id="PassivesAdded" type="LSString" value="Alert"/>
                      <attribute id="UUID" type="guid" value="f57bd72c-be64-4855-9e3a-bb7d7665e656"/>
                    </node>
                    <node id="Feat">
                      <attribute id="Name" type="FixedString" value="AbilityScoreIncrease"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Ability Improvement"/>
                      <attribute id="Description" type="TranslatedString" value="Increase one ability score."/>
                      <attribute id="Selectors" type="LSString" value="SelectAbilities(b9149c8e-52c8-46e5-9cb6-fc39301c05fe,2,2,FeatASI)"/>
                      <attribute id="UUID" type="guid" value="d215b9ad-9753-4d74-8ff9-24bf1dce53d6"/>
                      <attribute id="CanBeTakenMultipleTimes" type="bool" value="true"/>
                    </node>
                    <node id="Feat">
                      <attribute id="Name" type="FixedString" value="Tough"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Tough"/>
                      <attribute id="Description" type="TranslatedString" value="Hit point maximum increases by 2 for each level."/>
                      <attribute id="PassivesAdded" type="LSString" value="Tough"/>
                      <attribute id="UUID" type="guid" value="e8d1e7f6-d841-48ff-a83c-f1aaa16597ff"/>
                    </node>
                    <node id="Feat">
                      <attribute id="Name" type="FixedString" value="GreatWeaponMaster"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Great Weapon Master"/>
                      <attribute id="Description" type="TranslatedString" value="Attacks with heavy weapons can deal more damage."/>
                      <attribute id="PassivesAdded" type="LSString" value="GreatWeaponMaster_BonusAttack;GreatWeaponMaster_BonusDamage"/>
                      <attribute id="UUID" type="guid" value="c09815f7-282b-4ccf-bd89-a51caa1b550f"/>
                    </node>
                  </children>
                </node>
              </region>
            </save>
            """);
        string resources = Path.Combine(src, "ActionResourceDefinitions.lsx");
        File.WriteAllText(resources, """
            <?xml version="1.0" encoding="UTF-8"?>
            <save>
              <region id="ActionResourceDefinitions">
                <node id="root">
                  <children>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="SpellSlot"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Spell slots"/>
                      <attribute id="UUID" type="guid" value="d136c5d9-0ff0-43da-acce-a74a07f8d6bf"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="WarlockSpellSlot"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Warlock pact slots"/>
                      <attribute id="UUID" type="guid" value="e9127b70-22b7-42a1-b172-d02f828f260a"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="ChannelDivinity"/>
                      <attribute id="DisplayName" type="TranslatedString" handle="hChannelDivinityDisplay" value="ChannelDivinity"/>
                      <attribute id="ReplenishType" type="FixedString" value="ShortRest"/>
                      <attribute id="ShowOnActionResourcePanel" type="bool" value="True"/>
                      <attribute id="UUID" type="guid" value="028304ef-e4b7-4dfb-a7ec-cd87865cdb16"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="LayOnHandsCharge"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Lay on Hands Charge(s)"/>
                      <attribute id="ReplenishType" type="FixedString" value="Rest"/>
                      <attribute id="UUID" type="guid" value="c2d059f8-7369-4701-9a4c-f85c55d04db3"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="ChannelOath"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Channel Oath Charge"/>
                      <attribute id="ReplenishType" type="FixedString" value="ShortRest"/>
                      <attribute id="UUID" type="guid" value="c0503ecf-c3cd-4719-9cfd-05460a1db95a"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="Rage"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Rage Charge"/>
                      <attribute id="ReplenishType" type="FixedString" value="Rest"/>
                      <attribute id="UUID" type="guid" value="6740f9f4-125d-4321-89e0-771fccd64622"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="ArcaneRecoveryPoint"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Arcane Recovery Charge"/>
                      <attribute id="ReplenishType" type="FixedString" value="Rest"/>
                      <attribute id="UUID" type="guid" value="74737a08-7a77-457b-9740-ae363be2b80f"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="ActionPoint"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Action"/>
                      <attribute id="ReplenishType" type="FixedString" value="Turn"/>
                      <attribute id="UUID" type="guid" value="734cbcfb-8922-4b6d-8330-b2a7e4c14b6a"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="BonusActionPoint"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Bonus Action"/>
                      <attribute id="ReplenishType" type="FixedString" value="Turn"/>
                      <attribute id="UUID" type="guid" value="420c8df5-45c2-4253-93c2-7ec44e127930"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="ReactionActionPoint"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Reaction"/>
                      <attribute id="ReplenishType" type="FixedString" value="Turn"/>
                      <attribute id="ShowOnActionResourcePanel" type="bool" value="False"/>
                      <attribute id="UUID" type="guid" value="45ff0f48-b210-4024-972f-b64a44dc6985"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="Movement"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Movement Speed"/>
                      <attribute id="ReplenishType" type="FixedString" value="Turn"/>
                      <attribute id="UUID" type="guid" value="d6b2369d-84f0-4ca4-a3a7-62d2d192a185"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="SneakAttack_Charge"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Sneak Attack Charge"/>
                      <attribute id="IsHidden" type="bool" value="True"/>
                      <attribute id="ReplenishType" type="FixedString" value="Turn"/>
                      <attribute id="ShowOnActionResourcePanel" type="bool" value="False"/>
                      <attribute id="UUID" type="guid" value="1531b6ec-4ba8-4b0d-8411-422d8f51855f"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="Interrupt_Legendary_InfernalResistance"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Infernal Resistance"/>
                      <attribute id="IsHidden" type="bool" value="True"/>
                      <attribute id="ReplenishType" type="FixedString" value="Never"/>
                      <attribute id="UUID" type="guid" value="67581067-020c-4e0d-814f-963714479f8a"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="Interrupt_DivineStrike"/>
                      <attribute id="DisplayName" type="TranslatedString" value="%%% EMPTY"/>
                      <attribute id="IsHidden" type="bool" value="True"/>
                      <attribute id="ReplenishType" type="FixedString" value="Turn"/>
                      <attribute id="UUID" type="guid" value="666eed8f-adb0-4805-a6a8-abd90ae5c7f1"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="Interrupt_Indomitable"/>
                      <attribute id="DisplayName" type="TranslatedString" value="%%% EMPTY"/>
                      <attribute id="IsHidden" type="bool" value="True"/>
                      <attribute id="ReplenishType" type="FixedString" value="Rest"/>
                      <attribute id="UUID" type="guid" value="8052b721-3a96-4baf-82c0-6dfa27da6c05"/>
                    </node>
                  </children>
                </node>
              </region>
            </save>
            """);
        string classes = Path.Combine(src, "ClassDescriptions.lsx");
        File.WriteAllText(classes, """
            <?xml version="1.0" encoding="UTF-8"?>
            <save>
              <region id="ClassDescriptions">
                <node id="root">
                  <children>
                    <node id="ClassDescription">
                      <attribute id="Name" type="FixedString" value="Fighter"/>
                      <attribute id="UUID" type="guid" value="721dfac3-92d4-41f5-b773-b7072a86232f"/>
                      <attribute id="ProgressionTableUUID" type="guid" value="aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0001"/>
                    </node>
                  </children>
                </node>
              </region>
            </save>
            """);
        string progressions = Path.Combine(src, "Progressions.lsx");
        File.WriteAllText(progressions, """
            <?xml version="1.0" encoding="UTF-8"?>
            <save>
              <region id="Progressions">
                <node id="root">
                  <children>
                    <node id="Progression">
                      <attribute id="Level" type="uint8" value="4"/>
                      <attribute id="TableUUID" type="guid" value="aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0001"/>
                      <attribute id="Selectors" type="LSString" value="SelectFeat"/>
                    </node>
                    <node id="Progression">
                      <attribute id="Level" type="uint8" value="6"/>
                      <attribute id="TableUUID" type="guid" value="aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0001"/>
                      <attribute id="Selectors" type="LSString" value="SelectFeat"/>
                    </node>
                    <node id="Progression">
                      <attribute id="Level" type="uint8" value="8"/>
                      <attribute id="TableUUID" type="guid" value="aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0001"/>
                      <attribute id="Selectors" type="LSString" value="SelectFeat"/>
                    </node>
                    <node id="Progression">
                      <attribute id="Level" type="uint8" value="12"/>
                      <attribute id="TableUUID" type="guid" value="aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0001"/>
                      <attribute id="Selectors" type="LSString" value="SelectFeat"/>
                    </node>
                  </children>
                </node>
              </region>
            </save>
            """);

        var build = new LSLib.LS.PackageBuildData
        {
            Version = LSLib.LS.Enums.PackageVersion.V18,
            Compression = LSLib.LS.CompressionMethod.LZ4
        };
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(feats, "Public/Shared/Feats/Feats.lsx"));
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(resources, "Public/Shared/ActionResourceDefinitions/ActionResourceDefinitions.lsx"));
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(classes, "Public/Shared/ClassDescriptions/ClassDescriptions.lsx"));
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(progressions, "Public/Shared/Progressions/Progressions.lsx"));
        using var writer = LSLib.LS.PackageWriterFactory.Create(build, Path.Combine(data, "Shared.pak"));
        writer.Write();

        string locaDir = Path.Combine(data, "Localization");
        Directory.CreateDirectory(locaDir);
        string locaPath = Path.Combine(src, "english.loca");
        var loca = new LSLib.LS.LocaResource
        {
            Entries = new List<LSLib.LS.LocalizedText>
            {
                new() { Key = "hChannelDivinityDisplay", Version = 1, Text = "Channel Divinity" }
            }
        };
        LSLib.LS.LocaUtils.Save(loca, locaPath, LSLib.LS.LocaFormat.Loca);
        var locaBuild = new LSLib.LS.PackageBuildData
        {
            Version = LSLib.LS.Enums.PackageVersion.V18,
            Compression = LSLib.LS.CompressionMethod.LZ4
        };
        locaBuild.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(locaPath, "Localization/English/english.loca"));
        using var locaWriter = LSLib.LS.PackageWriterFactory.Create(locaBuild, Path.Combine(locaDir, "English.pak"));
        locaWriter.Write();
        return game;
    }

    private static string? FindBeforeAlertSave()
    {
        var lsv = Environment.GetEnvironmentVariable("BG3_BEFORE_ALERT_SAVE");
        if (!string.IsNullOrWhiteSpace(lsv) && File.Exists(lsv)) return lsv;
        return File.Exists("/tmp/alert-pair/before/before-alert.lsv") ? "/tmp/alert-pair/before/before-alert.lsv" : null;
    }

    private static string? FindAfterAlertSave()
    {
        var lsv = Environment.GetEnvironmentVariable("BG3_AFTER_ALERT_SAVE");
        if (!string.IsNullOrWhiteSpace(lsv) && File.Exists(lsv)) return lsv;
        return File.Exists("/tmp/alert-pair/after/after-alert.lsv") ? "/tmp/alert-pair/after/after-alert.lsv" : null;
    }

    private static string? FindForestV2Save()
    {
        var lsv = Environment.GetEnvironmentVariable("BG3_FOREST_V2_SAVE");
        if (!string.IsNullOrWhiteSpace(lsv) && File.Exists(lsv)) return lsv;
        foreach (var candidate in new[] { "/tmp/forest-v2b/forest-3h19m-v2.lsv", "/tmp/forest-v2/forest-3h19m-v2.lsv" })
        {
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

}
