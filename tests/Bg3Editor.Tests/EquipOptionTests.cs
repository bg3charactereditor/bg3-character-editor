using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

internal static class EquipFixtures
{
    public const string Source = "/tmp/bg3-test-saves/blighted-village-8h21m.lsv";
    public const string KillersSweetheart = "2f2d4bf3-6a14-43f5-81fe-e14aa9871215";

    public static EquipCharacter Fighter(params (int Slot, string Stats)[] worn) => Make("Lae'zel", "Githyanki", new[] { new CharacterClass("Fighter", "Champion") }, new string[0], worn);

    public static EquipCharacter Make(string name, string race, CharacterClass[] classes, string[] feats, (int Slot, string Stats)[] worn, string[]? templates = null) => new()
    {
        Name = name,
        Race = race,
        Classes = classes.ToList(),
        Feats = feats.ToList(),
        Worn = worn.Select((w, i) => new WornItem { Slot = w.Slot, EntityId = "00000000-0000-0000-0000-00000000000" + i, Stats = w.Stats, Template = templates?[i] ?? "" }).ToList()
    };

    public static EquipRequest Req(int index, string slot, string stats, string template = "") => new() { Index = index, GearSlot = slot, Stats = stats, Template = template, Name = stats };

    public static EquipDecision D(EquipPlan plan, int index) => plan.Decisions.Single(d => d.Request.Index == index);

    public static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    public static string Temp(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "bg3-equip-tests", name + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }
}

/// <summary>"Equip it for me" slot and hand rules.</summary>
public class GearEquipPlannerTests
{
    [Fact, Trait("Category", "Core")]
    public void Two_handed_main_takes_off_the_shield_and_keeps_the_off_hand_request_in_the_bags()
    {
        var ch = EquipFixtures.Fighter((3, "WPN_Longsword"), (4, "ARM_Shield"));
        var plan = GearEquipPlanner.Plan(ch, new[] { EquipFixtures.Req(0, "meleeMain", "WPN_Greatsword"), EquipFixtures.Req(1, "meleeOff", "ARM_Shield") });
        var main = EquipFixtures.D(plan, 0);
        Assert.Equal(EquipOutcome.Equip, main.Outcome);
        Assert.Equal(EquipSlots.MeleeMain, main.Slot);
        Assert.Equal("WPN_Longsword", main.TakesOff!.Stats);
        Assert.Equal(EquipOutcome.KeepInBags, EquipFixtures.D(plan, 1).Outcome);
        Assert.Contains("two-handed", EquipFixtures.D(plan, 1).Reason);
        Assert.Single(plan.ExtraRemovals);
        Assert.Equal("ARM_Shield", plan.ExtraRemovals[0].Item.Stats);
    }

    [Fact, Trait("Category", "Core")]
    public void Shield_goes_on_with_a_one_handed_main_but_not_with_a_two_handed_one()
    {
        var ok = GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[] { EquipFixtures.Req(0, "meleeMain", "WPN_Longsword"), EquipFixtures.Req(1, "meleeOff", "ARM_Shield") });
        Assert.Equal(EquipSlots.MeleeOff, EquipFixtures.D(ok, 1).Slot);
        var no = GearEquipPlanner.Plan(EquipFixtures.Fighter((3, "WPN_Greatsword")), new[] { EquipFixtures.Req(0, "meleeOff", "ARM_Shield") });
        Assert.Equal(EquipOutcome.KeepInBags, EquipFixtures.D(no, 0).Outcome);
        Assert.Contains("two-handed", EquipFixtures.D(no, 0).Reason);
    }

    [Fact, Trait("Category", "Core")]
    public void Dual_wield_needs_two_light_weapons_or_the_Dual_Wielder_feat()
    {
        var light = GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[] { EquipFixtures.Req(0, "meleeMain", "WPN_Shortsword"), EquipFixtures.Req(1, "meleeOff", "WPN_Dagger") });
        Assert.Equal(EquipSlots.MeleeOff, EquipFixtures.D(light, 1).Slot);
        var heavy = GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[] { EquipFixtures.Req(0, "meleeMain", "WPN_Longsword"), EquipFixtures.Req(1, "meleeOff", "WPN_Shortsword") });
        Assert.Equal(EquipOutcome.KeepInBags, EquipFixtures.D(heavy, 1).Outcome);
        Assert.Contains("Dual Wielder", EquipFixtures.D(heavy, 1).Reason);
        var feat = EquipFixtures.Make("Lae'zel", "Githyanki", new[] { new CharacterClass("Fighter", "") }, new[] { "Dual Wielder" }, new (int, string)[0]);
        var withFeat = GearEquipPlanner.Plan(feat, new[] { EquipFixtures.Req(0, "meleeMain", "WPN_Longsword"), EquipFixtures.Req(1, "meleeOff", "WPN_Shortsword") });
        Assert.Equal(EquipSlots.MeleeOff, EquipFixtures.D(withFeat, 1).Slot);
    }

    [Fact, Trait("Category", "Core")]
    public void New_one_handed_main_takes_off_an_off_hand_weapon_it_cannot_be_dual_wielded_with()
    {
        var plan = GearEquipPlanner.Plan(EquipFixtures.Fighter((3, "WPN_Dagger"), (4, "WPN_Dagger")), new[] { EquipFixtures.Req(0, "meleeMain", "WPN_Longsword") });
        Assert.Equal(EquipSlots.MeleeMain, EquipFixtures.D(plan, 0).Slot);
        Assert.Single(plan.ExtraRemovals);
        Assert.Equal(EquipSlots.MeleeOff, plan.ExtraRemovals[0].Item.Slot);
    }

    [Fact, Trait("Category", "Core")]
    public void Unknown_item_in_the_off_hand_keeps_the_new_main_weapon_in_the_bags()
    {
        var plan = GearEquipPlanner.Plan(EquipFixtures.Fighter((4, "NOT_A_REAL_STATS_NAME")), new[] { EquipFixtures.Req(0, "meleeMain", "WPN_Longsword") });
        Assert.Equal(EquipOutcome.KeepInBags, EquipFixtures.D(plan, 0).Outcome);
        Assert.Contains("can't tell", EquipFixtures.D(plan, 0).Reason);
        Assert.Empty(plan.ExtraRemovals);
    }

    [Fact, Trait("Category", "Core")]
    public void Two_rings_use_both_slots_and_a_kept_ring_keeps_its_slot()
    {
        var both = GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[] { EquipFixtures.Req(0, "ring1", "MAG_RiskyAttack_Ring"), EquipFixtures.Req(1, "ring2", "MAG_PHB_Ring_Of_Protection") });
        Assert.Equal(EquipSlots.Ring1, EquipFixtures.D(both, 0).Slot);
        Assert.Equal(EquipSlots.Ring2, EquipFixtures.D(both, 1).Slot);

        var worn = EquipFixtures.Make("Lae'zel", "Githyanki", new[] { new CharacterClass("Fighter", "") }, new string[0],
            new[] { (7, "MAG_RiskyAttack_Ring"), (12, "MAG_Critical_CriticalExecution_Ring") }, new[] { "", EquipFixtures.KillersSweetheart });
        var kept = GearEquipPlanner.Plan(worn, new[] { EquipFixtures.Req(0, "ring2", "MAG_PHB_Ring_Of_Protection") }, new[] { EquipFixtures.KillersSweetheart });
        Assert.Equal(EquipSlots.Ring1, EquipFixtures.D(kept, 0).Slot);
        Assert.Equal("MAG_RiskyAttack_Ring", EquipFixtures.D(kept, 0).TakesOff!.Stats);

        var full = EquipFixtures.Make("X", "Human", new[] { new CharacterClass("Fighter", "") }, new string[0],
            new[] { (7, "MAG_RiskyAttack_Ring"), (12, "MAG_Critical_CriticalExecution_Ring") }, new[] { "aaaa", EquipFixtures.KillersSweetheart });
        var none = GearEquipPlanner.Plan(full, new[] { EquipFixtures.Req(0, "ring1", "MAG_PHB_Ring_Of_Protection") }, new[] { "aaaa", EquipFixtures.KillersSweetheart });
        Assert.Equal(EquipOutcome.KeepInBags, EquipFixtures.D(none, 0).Outcome);
    }

    [Fact, Trait("Category", "Core")]
    public void Two_handed_bow_takes_off_a_ranged_off_hand_item()
    {
        var plan = GearEquipPlanner.Plan(EquipFixtures.Fighter((5, "WPN_HandCrossbow"), (6, "WPN_HandCrossbow")), new[] { EquipFixtures.Req(0, "ranged", "WPN_Longbow") });
        Assert.Equal(EquipSlots.RangedMain, EquipFixtures.D(plan, 0).Slot);
        Assert.Equal(EquipSlots.RangedOff, Assert.Single(plan.ExtraRemovals).Item.Slot);
    }

    [Fact, Trait("Category", "Core")]
    public void Spell_slot_items_stay_in_the_bags_with_the_equip_in_game_note()
    {
        var plan = GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[]
        {
            EquipFixtures.Req(0, "meleeOff", "MAG_BG_OfDevotion_Shield"),
            EquipFixtures.Req(1, "amulet", "MAG_LC_TheAmplifier_Amulet"),
            EquipFixtures.Req(2, "meleeMain", "WPN_Longsword")
        });
        foreach (int i in new[] { 0, 1 })
        {
            Assert.Equal(EquipOutcome.KeepInBags, EquipFixtures.D(plan, i).Outcome);
            Assert.Equal("Equip this one in game to get its extra spell slot.", EquipFixtures.D(plan, i).BagNote);
        }
        Assert.Equal(EquipOutcome.Equip, EquipFixtures.D(plan, 2).Outcome);
    }

    [Fact, Trait("Category", "Core")]
    public void Long_rest_charge_items_stay_in_the_bags_with_their_own_note()
    {
        var plan = GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[] { EquipFixtures.Req(0, "amulet", "MAG_OfTheDevout_Amulet") });
        Assert.Equal(EquipOutcome.KeepInBags, EquipFixtures.D(plan, 0).Outcome);
        Assert.Contains("Channel Divinity charge", EquipFixtures.D(plan, 0).BagNote);
    }

    [Fact, Trait("Category", "Core")]
    public void Unknown_data_wrong_slot_shapeshift_and_missing_inventories_keep_items_in_the_bags()
    {
        Assert.Equal(EquipOutcome.KeepInBags, EquipFixtures.D(GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[] { EquipFixtures.Req(0, "helmet", "NOT_A_REAL_STATS_NAME") }), 0).Outcome);
        var wrong = EquipFixtures.D(GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[] { EquipFixtures.Req(0, "helmet", "MAG_PHB_Ring_Of_Protection") }), 0);
        Assert.Equal(EquipOutcome.KeepInBags, wrong.Outcome);
        Assert.Contains("different slot", wrong.Reason);
        var inst = EquipFixtures.D(GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[] { EquipFixtures.Req(0, "instrument", "ARM_Countercharm_Instrument_Lute") }), 0);
        Assert.Equal(EquipOutcome.KeepInBags, inst.Outcome);
        var shifted = new EquipCharacter { Name = "Halsin", Shapeshifted = true };
        Assert.Contains("shapeshifted", EquipFixtures.D(GearEquipPlanner.Plan(shifted, new[] { EquipFixtures.Req(0, "helmet", "MAG_Infernal_Metal_Helmet") }), 0).Reason);
        var noInv = new EquipCharacter { Name = "Gale", HasInventories = false };
        Assert.Equal(EquipOutcome.KeepInBags, EquipFixtures.D(GearEquipPlanner.Plan(noInv, new[] { EquipFixtures.Req(0, "helmet", "MAG_Infernal_Metal_Helmet") }), 0).Outcome);
    }

    [Fact, Trait("Category", "Core")]
    public void Preview_lists_each_slot_what_comes_off_and_what_stays_in_the_bags()
    {
        var plan = GearEquipPlanner.Plan(EquipFixtures.Fighter((0, "UNI_ARM_Sarevok_Horned_Helmet")), new[]
        {
            EquipFixtures.Req(0, "helmet", "MAG_Infernal_Metal_Helmet"),
            EquipFixtures.Req(1, "amulet", "MAG_LC_TheAmplifier_Amulet")
        });
        var lines = plan.PreviewLines();
        Assert.Contains(lines, l => l.StartsWith("Helmet: puts on MAG_Infernal_Metal_Helmet; takes off") && l.Contains("Lae'zel's bags"));
        Assert.Contains(lines, l => l.StartsWith("Stays in the bags: MAG_LC_TheAmplifier_Amulet") && l.Contains("spell slot"));
    }
}

/// <summary>Proficiency warnings for "Equip it for me".</summary>
public class EquipProficiencyTests
{
    [Fact, Trait("Category", "Core")]
    public void Fighter_in_heavy_armour_and_greatsword_gets_no_warning()
    {
        var plan = GearEquipPlanner.Plan(EquipFixtures.Fighter(), new[]
        {
            EquipFixtures.Req(0, "armour", "ARM_Plate_Body"),
            EquipFixtures.Req(1, "meleeMain", "WPN_Greatsword"),
            EquipFixtures.Req(2, "boots", "MAG_EndGame_Metal_Boots")
        });
        Assert.Empty(plan.ProficiencyWarnings);
    }

    [Fact, Trait("Category", "Core")]
    public void Wizard_in_plate_and_shield_is_warned_by_name_and_item()
    {
        // A High Elf wizard: no armour or shield proficiency. (Humans get shields and light armour from Human Militia.)
        var gale = EquipFixtures.Make("Gale", "Elf_HighElf", new[] { new CharacterClass("Wizard", "EvocationSchool") }, new string[0], new (int, string)[0]);
        var plan = GearEquipPlanner.Plan(gale, new[] { EquipFixtures.Req(0, "armour", "ARM_Plate_Body"), EquipFixtures.Req(1, "meleeOff", "ARM_Shield") });
        string all = string.Join(" | ", plan.ProficiencyWarnings);
        Assert.True(plan.ProficiencyWarnings.Any(w => w.Contains("Gale") && w.Contains("ARM_Plate_Body")), all);
        Assert.True(plan.ProficiencyWarnings.Any(w => w.Contains("Gale") && w.Contains("ARM_Shield")), all);
    }

    [Fact, Trait("Category", "Core")]
    public void Human_militia_gives_shields_so_a_human_wizard_with_a_shield_is_not_warned()
    {
        var gale = EquipFixtures.Make("Gale", "Human", new[] { new CharacterClass("Wizard", "") }, new string[0], new (int, string)[0]);
        Assert.Empty(GearEquipPlanner.Plan(gale, new[] { EquipFixtures.Req(0, "meleeOff", "ARM_Shield") }).ProficiencyWarnings);
    }

    [Fact, Trait("Category", "Core")]
    public void Self_proficient_armour_needs_no_class_proficiency()
    {
        var gale = EquipFixtures.Make("Gale", "Human", new[] { new CharacterClass("Wizard", "") }, new string[0], new (int, string)[0]);
        var plan = GearEquipPlanner.Plan(gale, new[] { EquipFixtures.Req(0, "armour", "MAG_Infernal_Plate_Armor") });
        Assert.Empty(plan.ProficiencyWarnings);
    }

    [Fact, Trait("Category", "Core")]
    public void Unknown_class_says_it_could_not_tell()
    {
        var who = EquipFixtures.Make("Minthara", "Drow_Lolth", new CharacterClass[0], new string[0], new (int, string)[0]);
        var plan = GearEquipPlanner.Plan(who, new[] { EquipFixtures.Req(0, "armour", "ARM_Plate_Body") });
        Assert.Contains(plan.ProficiencyWarnings, w => w.Contains("Minthara") && w.Contains("ouldn't tell"));
    }
}

/// <summary>Slot and spell-slot data from the game's stat files.</summary>
public class GearEquipDataTests
{
    [Fact, Trait("Category", "Core")]
    public void Every_gear_set_item_has_complete_slot_data()
    {
        var missing = new List<string>();
        foreach (var build in GearSetCatalog.Document.Builds)
            foreach (var stage in new[] { "early", "mid", "late" })
            {
                var set = build.Set(stage);
                if (set == null) continue;
                var preview = GearPreviewBuilder.Build(build, set, null);
                foreach (var row in preview.Rows.Where(r => !r.Empty && !r.Consumable))
                    foreach (var c in row.Choices)
                    {
                        var info = GearEquipData.Find(GearPreviewBuilder.LibraryItem(c.Item.Template)?.Stats ?? c.Item.Stats, c.Item.Template);
                        if (info == null || !info.Complete) missing.Add(c.Item.GameName);
                    }
            }
        Assert.Empty(missing.Distinct());
    }

    [Fact, Trait("Category", "Core")]
    public void Long_rest_spell_slot_items_are_flagged()
    {
        Assert.True(GearEquipData.Find("MAG_BG_OfDevotion_Shield")!.GrantsSpellSlot);
        Assert.True(GearEquipData.Find("MAG_LC_TheAmplifier_Amulet")!.GrantsSpellSlot);
        Assert.False(GearEquipData.Find("MAG_Infernal_Plate_Armor")!.GrantsSpellSlot);
        Assert.True(GearEquipData.Find("MAG_Infernal_Plate_Armor")!.SelfProficient);
        Assert.True(GearEquipData.Find("MAG_Giantslayer_Greatsword")!.IsTwoHanded);
    }
}

/// <summary>Writes, reads back and labels real placements in a game-made save.</summary>
public class ItemEquipperSaveTests
{
    private static (LoadedSave Loaded, PartyMember Laezel) Load()
    {
        var loaded = new SaveService().Load(EquipFixtures.Source);
        return (loaded, loaded.Characters.Single(c => c.DisplayName == "Lae'zel"));
    }

    private static List<ItemAddition> LateSet(PartyMember laezel, LoadedSave loaded, bool equip, out List<string> keep)
    {
        var build = GearSetCatalog.FindBuild("fighter-two-handed")!;
        var (templates, stats) = GearInventoryReader.Carried(loaded, laezel);
        var ctx = new GearCharacterContext { Name = laezel.DisplayName, ClassName = laezel.ClassName ?? "", Level = laezel.Level, EntitledLevel = laezel.EntitledLevel, OwnedTemplates = templates, OwnedStats = stats };
        var preview = GearPreviewBuilder.Build(build, build.Set("late")!, ctx);
        keep = GearEquipSetup.KeepTemplates(preview);
        return GearEquipSetup.CheckedAdditions(preview, equip);
    }

    [Fact, Trait("Category", "Core")]
    public void Placement_label_uses_real_placement_not_the_wielded_mark()
    {
        var (loaded, laezel) = Load();
        var blob = loaded.CharacterData!;
        var labels = new Dictionary<string, string>();
        foreach (var item in ItemAdder.ReadFactoryItems(loaded.Globals!))
            if (blob.EntityIndex.TryGetValue(item.EntityId, out int e)) labels.TryAdd(item.EntityId, ItemEquipper.PlacementLabel(blob, e));
        var worn = ItemEquipper.ReadWorn(loaded.Globals!, blob, laezel.EntityId);
        Assert.Contains(worn, w => w.Stats == "MAG_Infernal_Plate_Armor");
        Assert.All(worn, w => Assert.Equal("equipped", labels[w.EntityId]));
        // The flaming greatsword in her bags still carries a Wielded mark from when she wore it.
        var bagSword = ItemAdder.ReadFactoryItems(loaded.Globals!).First(f => f.Stats == "MAG_Fire_AlwaysDippedInFire_Greatsword" && blob.EntityIndex.ContainsKey(f.EntityId)
            && blob.TryOwnerRow(ItemEquipper.Wielded, blob.EntityIndex[f.EntityId], out _));
        Assert.Equal("carried", labels[bagSword.EntityId]);
    }

    [Fact, Trait("Category", "Core")]
    public void Equip_on_puts_the_set_on_moves_old_gear_to_her_bags_and_reads_back()
    {
        string before = EquipFixtures.Sha(EquipFixtures.Source);
        var (loaded, laezel) = Load();
        var additions = LateSet(laezel, loaded, equip: true, out var keep);
        Assert.Equal(6, additions.Count(a => a.EquipGearSlot.Length > 0));
        var request = new SaveEditRequest { NewSaveName = "Equip Test" };
        request.Characters.Add(new CharacterEdit { EntityId = laezel.EntityId, AddedItems = additions, EquipKeepTemplates = keep });
        string story = EquipFixtures.Temp("story"), backup = EquipFixtures.Temp("backup");
        var result = new SaveService().Export(EquipFixtures.Source, request, backup, story);
        Assert.Equal(6, result.ItemsEquipped);
        Assert.Equal(before, EquipFixtures.Sha(EquipFixtures.Source));

        var again = new SaveService().Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        var lz = again.Characters.Single(c => c.EntityId == laezel.EntityId);
        var worn = ItemEquipper.ReadWorn(again.Globals!, again.CharacterData!, lz.EntityId).ToDictionary(w => w.Slot, w => w.Stats);
        Assert.Equal("MAG_Infernal_Metal_Helmet", worn[0]);
        Assert.Equal("MAG_Infernal_Plate_Armor", worn[1]);
        Assert.Equal("MAG_PHB_CloakOfDisplacement_Cloak", worn[2]);
        Assert.Equal("MAG_Giantslayer_Greatsword", worn[3]);
        Assert.Equal("MAG_WYR_Hellrider_Longbow", worn[5]);
        Assert.Equal("MAG_PHB_Ring_Of_Protection", worn[7]);
        Assert.Equal("MAG_EndGame_Metal_Boots", worn[9]);
        Assert.Equal("MAG_Infernal_Metal_Gloves", worn[10]);
        Assert.Equal("MAG_ofGreaterHealth_Amulet", worn[11]);
        Assert.Equal("MAG_Critical_CriticalExecution_Ring", worn[12]);
        Assert.False(worn.ContainsKey(4));

        var inv = ItemEquipper.FindInventories(again.CharacterData!, lz.EntityId)!;
        var bagKeys = ItemEquipper.Entries(again.CharacterData!, inv.Bags).Select(e => e.Key).ToList();
        Assert.Equal(bagKeys.Count, bagKeys.Distinct().Count());
        var bagStats = ItemEquipper.Entries(again.CharacterData!, inv.Bags).Select(e => ItemEquipper.SlotItem(again.CharacterData!, e.SlotData)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var off in ItemEquipper.ReadWorn(loaded.Globals!, loaded.CharacterData!, laezel.EntityId).Where(w => w.Slot is 0 or 2 or 3 or 7 or 9 or 10))
            Assert.Contains(off.EntityId, bagStats);
        Assert.Equal(laezel.Abilities.ToArray(), lz.Abilities.ToArray());
        Assert.Equal(laezel.Level, lz.Level);
    }

    [Fact, Trait("Category", "Core")]
    public void Equip_off_leaves_everything_worn_as_it_was()
    {
        var (loaded, laezel) = Load();
        var additions = LateSet(laezel, loaded, equip: false, out _);
        Assert.All(additions, a => Assert.Equal("", a.EquipGearSlot));
        var request = new SaveEditRequest { NewSaveName = "Equip Off Test" };
        request.Characters.Add(new CharacterEdit { EntityId = laezel.EntityId, AddedItems = additions });
        var result = new SaveService().Export(EquipFixtures.Source, request, EquipFixtures.Temp("backup"), EquipFixtures.Temp("story"));
        Assert.Equal(0, result.ItemsEquipped);
        Assert.Empty(result.EquipReport);
        var again = new SaveService().Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        foreach (var c in loaded.Characters)
        {
            var w0 = ItemEquipper.ReadWorn(loaded.Globals!, loaded.CharacterData!, c.EntityId).Select(w => w.Slot + w.EntityId);
            var w1 = ItemEquipper.ReadWorn(again.Globals!, again.CharacterData!, c.EntityId).Select(w => w.Slot + w.EntityId);
            Assert.Equal(w0, w1);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Readback_refuses_a_placement_that_does_not_match_the_plan()
    {
        var (loaded, laezel) = Load();
        var worn = ItemEquipper.ReadWorn(loaded.Globals!, loaded.CharacterData!, laezel.EntityId);
        var helmet = worn.Single(w => w.Slot == 0);
        var request = new SaveEditRequest();
        // Expect the helmet in the gloves slot: the unchanged save must fail the check.
        var wrong = new[] { new EquipExpectation(laezel.EntityId, helmet.EntityId, true, 10, null) };
        Assert.Throws<SaveFormatException>(() => EquipReadback.Verify(loaded, loaded, request, wrong));
        // Expect it in the bags: also refused.
        var bags = new[] { new EquipExpectation(laezel.EntityId, helmet.EntityId, false, -1, null) };
        Assert.Throws<SaveFormatException>(() => EquipReadback.Verify(loaded, loaded, request, bags));
        // The true placement passes.
        EquipReadback.Verify(loaded, loaded, request, new[] { new EquipExpectation(laezel.EntityId, helmet.EntityId, true, 0, null) });
    }
}
