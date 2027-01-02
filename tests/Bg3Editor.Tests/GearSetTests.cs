using System.Text.Json.Nodes;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>Build gear sets: data, preview logic and the optional score/level changes.</summary>
public class GearSetDataTests
{
    [Fact, Trait("Category", "Core")]
    public void Embedded_data_passes_validation_against_the_built_in_library()
    {
        var doc = GearSetCatalog.Parse(GearSetCatalog.ReadEmbedded());
        var errors = GearSetCatalog.Validate(doc);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        Assert.Equal(31, doc.Builds.Count);
        Assert.Equal(93, doc.Builds.Sum(b => b.GearSets.Count));
        Assert.Equal(10, doc.Companions.Count);
        Assert.Empty(GearSetCatalog.LoadErrors);
    }

    [Fact, Trait("Category", "Core")]
    public void Every_template_exists_is_not_refused_and_fits_its_slot()
    {
        var lib = BuiltInItemCatalog.All.ToDictionary(i => i.Template, StringComparer.OrdinalIgnoreCase);
        int rows = 0;
        var distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, set, top, it, _, consumable) in GearSetCatalog.AllRows(GearSetCatalog.Document))
        {
            rows++;
            distinct.Add(it.Template);
            Assert.True(lib.ContainsKey(it.Template), it.GameName + " missing");
            Assert.False(ItemCatalogFilter.IsExcluded(lib[it.Template]));
            if (!consumable)
            {
                string slot = string.IsNullOrEmpty(it.Slot) ? top.Slot : it.Slot;
                if (slot.StartsWith("ring")) Assert.Equal("Ring", lib[it.Template].Slot);
            }
            Assert.False(string.IsNullOrWhiteSpace(it.GameName));
        }
        Assert.True(rows >= 965);
        Assert.True(distinct.Count >= 164);
    }

    [Fact, Trait("Category", "Core")]
    public void Alternatives_are_validated_too()
    {
        var node = JsonNode.Parse(GearSetCatalog.ReadEmbedded())!;
        var items = node["builds"]![0]!["gearSets"]![0]!["items"]!.AsArray();
        // An item from another slot (v1 and v2 order their slots differently, so find one by slot).
        var other = items.First(i => i!["slot"]!.ToString() != items[0]!["slot"]!.ToString())!;
        var alt = JsonNode.Parse(other.ToJsonString())!.AsObject();
        alt.Remove("alternatives");
        items[0]!["alternatives"] = new JsonArray(alt);
        var doc = GearSetCatalog.Parse(node.ToJsonString());
        Assert.Contains(GearSetCatalog.Validate(doc), e => e.Contains("alternative " + other["gameName"] + " is for slot " + other["slot"]));
        var alt2 = JsonNode.Parse(alt.ToJsonString())!.AsObject();
        alt2["slot"] = "helmet";
        items[0]!["alternatives"] = new JsonArray(alt2);
        doc = GearSetCatalog.Parse(node.ToJsonString());
        Assert.Contains(GearSetCatalog.Validate(doc), e => e.Contains("does not fit helmet"));

        var bad = JsonNode.Parse(items[0]!.ToJsonString())!.AsObject();
        bad["template"] = "00000000-0000-0000-0000-000000000000";
        items[0]!["alternatives"] = new JsonArray(bad);
        doc = GearSetCatalog.Parse(node.ToJsonString());
        Assert.Contains(GearSetCatalog.Validate(doc), e => e.Contains("not in the built-in library") && e.Contains("alternative"));
    }

    [Fact, Trait("Category", "Core")]
    public void Bloodthirst_uses_the_plain_magical_dagger_template()
    {
        var rows = GearSetCatalog.AllRows(GearSetCatalog.Document).Where(r => r.Item.GameName == "Bloodthirst").ToList();
        Assert.NotEmpty(rows);
        foreach (var r in rows)
        {
            Assert.Equal("d90abf24-3c4e-4bbf-84aa-def05ca9962a", r.Item.Template);
            Assert.Equal("MAG_WYR_Orin_Bhaalist_Dagger", r.Item.Stats);
            Assert.Equal("Bloodthirst", r.Item.GameName);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Embedded_data_is_the_five_option_v2_list()
    {
        var doc = GearSetCatalog.Document;
        Assert.Equal(2, doc.SchemaVersion);
        var slots = doc.Builds.SelectMany(b => b.GearSets).SelectMany(g => g.Items).ToList();
        Assert.Equal(1005, slots.Count);
        // Bhaalist Armour is left out (see GearSetRefusedItemTests): the 5 slots that named it and the 2 that offered it as an
        // alternative keep 3 alternatives; every other slot keeps 4.
        Assert.Equal(5, slots.Count(i => i.Note.Contains("Bhaalist Armour (the guide's pick) is left out")));
        Assert.Equal(7, slots.Count(i => i.Alternatives!.Count == 3));
        Assert.All(slots, i => Assert.InRange(i.Alternatives!.Count, 3, 4));
        var distinct = slots.SelectMany(i => new[] { i }.Concat(i.Alternatives!)).Select(i => i.Template).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Assert.Equal(238, distinct);
    }

    [Fact, Trait("Category", "Core")]
    public void Companion_recommendations_point_to_real_builds()
    {
        Assert.Equal("fighter-two-handed", GearSetCatalog.CompanionFor("Lae'zel")!.BuildId);
        Assert.Equal("rogue-thief", GearSetCatalog.CompanionFor("Astarion")!.BuildId);
        Assert.Null(GearSetCatalog.CompanionFor("Tav"));
    }
}

public class GearPreviewTests
{
    private static (GearBuild, GearStageSet) Set(string build, string stage)
    {
        var b = GearSetCatalog.FindBuild(build)!;
        return (b, b.Set(stage)!);
    }

    private static GearCharacterContext Character(string cls = "Fighter", int level = 4) => new()
    {
        Name = "Tav", ClassName = cls, Level = level, EntitledLevel = level,
        BaseAbilities = new[] { 15, 14, 15, 8, 10, 8 }, AbilityBonuses = new[] { 2, 0, 1, 0, 0, 0 }
    };

    [Fact, Trait("Category", "Core")]
    public void Top_picks_are_selected_and_consumables_start_unticked()
    {
        var (b, s) = Set("fighter-two-handed", "early");
        var p = GearPreviewBuilder.Build(b, s, Character());
        foreach (var row in p.Rows.Where(r => !r.Empty)) Assert.Equal(0, row.SelectedIndex);
        Assert.All(p.Rows.Where(r => r.Consumable), r => Assert.False(r.Checked));
        Assert.All(p.Rows.Where(r => !r.Empty && !r.Consumable), r => Assert.True(r.Checked));
        var adds = GearPreviewBuilder.CheckedAdditions(p);
        Assert.Equal(s.Items.Count, adds.Count);
        Assert.Equal(s.Items.Select(i => i.Template).OrderBy(x => x), adds.Select(a => a.Template).OrderBy(x => x));
    }

    [Fact, Trait("Category", "Core")]
    public void Owned_items_start_unticked_with_an_already_has_one_note_but_can_be_ticked()
    {
        var (b, s) = Set("fighter-two-handed", "early");
        var c = Character();
        var helm = s.Items.First(i => i.Slot == "helmet");
        c.OwnedTemplates.Add(helm.Template);
        var p = GearPreviewBuilder.Build(b, s, c);
        var row = p.Rows.First(r => r.Slot == "helmet");
        Assert.False(row.Checked);
        Assert.Contains(row.Notes, n => n.Contains("Already has one"));
        row.Checked = true;
        Assert.Contains(GearPreviewBuilder.CheckedAdditions(p), a => a.Template == helm.Template);
    }

    [Fact, Trait("Category", "Core")]
    public void Queued_items_start_unticked()
    {
        var (b, s) = Set("fighter-two-handed", "early");
        var c = Character();
        var boots = s.Items.First(i => i.Slot == "boots");
        c.QueuedTemplates.Add(boots.Template);
        var p = GearPreviewBuilder.Build(b, s, c);
        var row = p.Rows.First(r => r.Slot == "boots");
        Assert.False(row.Checked);
        Assert.Contains(row.Notes, n => n.Contains("Already queued"));
    }

    [Fact, Trait("Category", "Core")]
    public void Proficiency_note_follows_the_character_class()
    {
        var (b, s) = Set("fighter-two-handed", "early");
        var armour = s.Items.First(i => i.Slot == "armour");
        Assert.Equal("HeavyArmor", armour.ProficiencyGroup);
        var wizard = GearPreviewBuilder.Build(b, s, Character("Wizard"));
        Assert.Contains(wizard.Rows.First(r => r.Slot == "armour").Notes, n => n.Contains("may not be proficient with heavy armour"));
        var fighter = GearPreviewBuilder.Build(b, s, Character("Fighter"));
        Assert.DoesNotContain(fighter.Rows.First(r => r.Slot == "armour").Notes, n => n.Contains("proficient"));
        // A note never blocks: the row is still checked.
        Assert.True(wizard.Rows.First(r => r.Slot == "armour").Checked);
    }

    [Fact, Trait("Category", "Core")]
    public void Rogue_early_queues_two_hand_crossbows()
    {
        var (b, s) = Set("rogue-thief", "early");
        var p = GearPreviewBuilder.Build(b, s, Character("Rogue"));
        var adds = GearPreviewBuilder.CheckedAdditions(p);
        Assert.Equal(2, adds.Count(a => a.DisplayName == "Hand Crossbow +1"));
    }

    [Fact, Trait("Category", "Core")]
    public void Quest_notes_are_shown()
    {
        var (b, s) = Set("fighter-two-handed", "early");
        var p = GearPreviewBuilder.Build(b, s, Character());
        Assert.Contains(p.Rows.First(r => r.Slot == "ring1").Notes, n => n.Contains("Sacred Idol"));
    }

    private static GearItem Copy(GearItem src, string? name = null) => new()
    {
        Slot = src.Slot, SlotLabel = src.SlotLabel, GameName = name ?? src.GameName, LibraryName = src.LibraryName, Template = src.Template,
        Stats = src.Stats, LibrarySlot = src.LibrarySlot, ProficiencyGroup = src.ProficiencyGroup, ArmorType = src.ArmorType,
        Rarity = src.Rarity, ActFound = src.ActFound, Amount = src.Amount, Optional = src.Optional, Reason = "test option", Note = "", Wiki = src.Wiki,
        TwoHanded = src.TwoHanded, Shield = src.Shield
    };

    /// <summary>Small v2-style test data: alternatives on a few slots.</summary>
    private static (GearBuild, GearStageSet) WithAlternatives(string build, string stage)
    {
        var doc = GearSetCatalog.Parse(GearSetCatalog.ReadEmbedded());
        var b = doc.Builds.First(x => x.Id == build);
        var s = b.Set(stage)!;
        return (b, s);
    }

    [Fact, Trait("Category", "Core")]
    public void Choosing_a_two_handed_main_weapon_unticks_a_ticked_off_hand_with_a_note()
    {
        var (b, s) = WithAlternatives("rogue-thief", "early");
        var main = s.Items.First(i => i.Slot == "meleeMain");
        var twoHanded = GearSetCatalog.Document.Builds.SelectMany(x => x.GearSets).SelectMany(x => x.Items).First(i => i.IsTwoHanded);
        var alt = Copy(twoHanded);
        alt.Slot = "meleeMain";
        main.Alternatives = new List<GearItem> { alt };
        var c = Character("Rogue");
        var p = GearPreviewBuilder.Build(b, s, c);
        var off = p.Rows.First(r => r.Slot == "meleeOff");
        Assert.True(off.Checked);
        var mainRow = p.Rows.First(r => r.Slot == "meleeMain");
        Assert.Equal(2, mainRow.Choices.Count);
        GearPreviewBuilder.Choose(p, mainRow, alt, c);
        Assert.False(off.Checked);
        Assert.Contains(p.Messages, m => m.Contains("two-handed"));
        Assert.Contains(off.Notes, n => n.Contains("two-handed"));
    }

    [Fact, Trait("Category", "Core")]
    public void Changing_a_choice_recalculates_owned_notes_and_back_to_top_picks_restores()
    {
        var (b, s) = WithAlternatives("fighter-two-handed", "early");
        var helm = s.Items.First(i => i.Slot == "helmet");
        var other = s.Items.First(i => i.Slot == "boots");
        var alt = Copy(other);
        alt.Slot = "helmet";
        helm.Alternatives = new List<GearItem> { alt };
        var c = Character();
        c.OwnedTemplates.Add(other.Template);
        var p = GearPreviewBuilder.Build(b, s, c);
        var row = p.Rows.First(r => r.Slot == "helmet");
        Assert.True(row.Checked);
        GearPreviewBuilder.Choose(p, row, alt, c);
        Assert.Equal(1, row.SelectedIndex);
        Assert.Contains(row.Notes, n => n.Contains("Already has one"));
        Assert.False(row.Checked);
        GearPreviewBuilder.BackToTopPicks(p, c);
        Assert.Equal(0, row.SelectedIndex);
        Assert.True(row.Checked);
    }

    [Fact, Trait("Category", "Core")]
    public void Same_item_in_two_slots_is_allowed()
    {
        var (b, s) = WithAlternatives("fighter-two-handed", "early");
        var ring2 = s.Items.First(i => i.Slot == "ring2");
        var ring1 = s.Items.First(i => i.Slot == "ring1");
        ring2.Alternatives = new List<GearItem> { Copy(ring1) };
        var p = GearPreviewBuilder.Build(b, s, Character());
        var row = p.Rows.First(r => r.Slot == "ring2");
        GearPreviewBuilder.Choose(p, row, ring2.Alternatives[0], Character());
        Assert.True(row.Checked);
        Assert.True(p.Rows.First(r => r.Slot == "ring1").Checked);
        Assert.Equal(2, GearPreviewBuilder.CheckedAdditions(p).Count(a => a.Template == ring1.Template));
    }

    [Fact, Trait("Category", "Core")]
    public void Later_act_options_are_labelled_and_hidden_by_the_act_filter_only_when_it_is_on()
    {
        var (b, s) = WithAlternatives("fighter-two-handed", "early");
        var helm = s.Items.First(i => i.Slot == "helmet");
        var late = GearSetCatalog.FindBuild("fighter-two-handed")!.Set("late")!.Items.First(i => i.Slot == "helmet");
        var alt = Copy(late);
        alt.Slot = "helmet";
        alt.BeyondStage = true;
        helm.Alternatives = new List<GearItem> { alt };
        var p = GearPreviewBuilder.Build(b, s, Character());
        var row = p.Rows.First(r => r.Slot == "helmet");
        Assert.False(p.OnlyThisActOrEarlier);
        Assert.Contains("normally Act 3", row.Choices[1].Label);
        Assert.Equal(2, GearPreviewBuilder.VisibleChoices(p, row).Count);
        p.OnlyThisActOrEarlier = true;
        Assert.Single(GearPreviewBuilder.VisibleChoices(p, row));
        GearPreviewBuilder.Choose(p, row, alt, Character());
        Assert.Equal(2, GearPreviewBuilder.VisibleChoices(p, row).Count);
        Assert.Contains(row.Notes, n => n.Contains("Normally found in Act 3"));
    }

    [Fact, Trait("Category", "Core")]
    public void The_two_Sentient_Amulet_versions_are_told_apart_by_rarity()
    {
        var (b, s) = Set("monk-open-hand", "late");
        var p = GearPreviewBuilder.Build(b, s, Character("Monk", 12));
        var row = p.Rows.First(r => r.Slot == "amulet");
        var labels = row.Choices.Where(c => c.Item.GameName == "Sentient Amulet").Select(c => c.Label).ToList();
        Assert.Equal(2, labels.Count);
        Assert.Contains(labels, l => l.StartsWith("Sentient Amulet (rare)"));
        Assert.Contains(labels, l => l.StartsWith("Sentient Amulet (very rare)"));
        Assert.Equal(labels.Count, labels.Distinct().Count());
        // Options with a unique name get no rarity tag.
        Assert.All(row.Choices.Where(c => c.Item.GameName != "Sentient Amulet"), c => Assert.Equal("", c.RarityTag));
    }

    [Fact, Trait("Category", "Core")]
    public void A_later_act_top_pick_is_labelled_normally_Act_2()
    {
        var (b, s) = Set("fighter-two-handed", "early");
        var p = GearPreviewBuilder.Build(b, s, Character());
        var cloak = p.Rows.First(r => r.Slot == "cloak");
        Assert.True(cloak.Choices[0].Item.IsBeyondStage);
        Assert.Contains("normally Act 2", cloak.Choices[0].Label);
    }

}

public class GearOptionsTests
{
    private static GearCharacterContext Character(int level, int[] bases, int[] bonuses) => new()
    {
        Name = "Tav", ClassName = "Fighter", Level = level, EntitledLevel = level, BaseAbilities = bases, AbilityBonuses = bonuses
    };

    [Fact, Trait("Category", "Core")]
    public void Options_off_change_nothing()
    {
        var b = GearSetCatalog.FindBuild("fighter-two-handed")!;
        var plan = GearOptionsPlanner.Plan(b, b.Set("late")!, Character(3, new[] { 10, 10, 10, 10, 10, 10 }, new[] { 2, 0, 1, 0, 0, 0 }), false, false, false);
        Assert.Null(plan.NewLevel);
        Assert.False(GearOptionsPlanner.ScoresAllowed(plan, false));
    }

    [Fact, Trait("Category", "Core")]
    public void Scores_write_the_point_buy_part_and_keep_bonuses()
    {
        var b = GearSetCatalog.FindBuild("fighter-two-handed")!;
        var plan = GearOptionsPlanner.Plan(b, b.Set("early")!, Character(3, new[] { 10, 10, 10, 8, 10, 8 }, new[] { 2, 0, 1, 0, 0, 0 }), true, false, false);
        var scores = GearOptionsPlanner.BaseScores(plan);
        Assert.Equal(new[] { 15, 14, 15, 8, 10, 8 }, scores.ToArray());
        Assert.False(plan.AnyScoreLowers);
        Assert.True(GearOptionsPlanner.ScoresAllowed(plan, false));
    }

    [Fact, Trait("Category", "Core")]
    public void Lowering_a_score_needs_the_extra_confirmation()
    {
        var b = GearSetCatalog.FindBuild("fighter-two-handed")!;
        var plan = GearOptionsPlanner.Plan(b, b.Set("early")!, Character(8, new[] { 15, 14, 15, 8, 14, 8 }, new[] { 2, 0, 1, 0, 0, 0 }), true, false, false);
        Assert.True(plan.AnyScoreLowers);
        Assert.True(plan.NeedsLoweringConfirmation);
        Assert.Contains(plan.Warnings, w => w.Contains("Wisdom 14 to 10"));
        Assert.Contains(plan.Warnings, w => w.Contains("Ability Improvement"));
        Assert.False(GearOptionsPlanner.ScoresAllowed(plan, false));
        Assert.True(GearOptionsPlanner.ScoresAllowed(plan, true));
    }

    [Fact, Trait("Category", "Core")]
    public void Level_is_raised_only_when_higher_and_never_lowered()
    {
        var b = GearSetCatalog.FindBuild("fighter-two-handed")!;
        var low = GearOptionsPlanner.Plan(b, b.Set("mid")!, Character(4, new int[6], new int[6]), false, true, false);
        Assert.Equal(9, low.NewLevel);
        var high = GearOptionsPlanner.Plan(b, b.Set("early")!, Character(7, new int[6], new int[6]), false, true, false);
        Assert.Null(high.NewLevel);
        Assert.False(high.LevelOptionEnabled);
        Assert.Contains("already level 7", high.LevelOptionText);
    }

    [Fact, Trait("Category", "Core")]
    public void A_pending_level_change_is_not_overwritten()
    {
        var b = GearSetCatalog.FindBuild("fighter-two-handed")!;
        var c = Character(4, new int[6], new int[6]);
        c.PendingLevel = 6;
        var plan = GearOptionsPlanner.Plan(b, b.Set("late")!, c, false, true, false);
        Assert.Null(plan.NewLevel);
        Assert.Contains(plan.Notes, n => n.Contains("pending change to level 6"));
    }

    [Fact, Trait("Category", "Core")]
    public void Unusual_bonuses_show_the_resulting_scores()
    {
        var b = GearSetCatalog.FindBuild("fighter-two-handed")!;
        var plan = GearOptionsPlanner.Plan(b, b.Set("early")!, Character(3, new[] { 10, 10, 10, 10, 10, 10 }, new[] { 3, 0, 1, 0, 0, 0 }), true, false, false);
        Assert.Contains(plan.Notes, n => n.Contains("not the usual +2/+1") && n.Contains("Strength 18"));
    }

    [Fact, Trait("Category", "Core")]
    public void Guidance_lists_class_split_and_feats_as_guidance_only()
    {
        var b = GearSetCatalog.FindBuild("fighter-two-handed")!;
        string g = GearOptionsPlanner.Guidance(b, b.Set("early")!);
        Assert.Contains("Great Weapon Master", g);
        Assert.Contains("never writes them", g);
    }
}
