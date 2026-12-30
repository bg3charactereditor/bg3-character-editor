namespace Bg3Editor.Core;

/// <summary>Equipment slot numbers the game uses in a character's equipment inventory.</summary>
public static class EquipSlots
{
    public const int Helmet = 0, Armour = 1, Cloak = 2, MeleeMain = 3, MeleeOff = 4, RangedMain = 5, RangedOff = 6,
        Ring1 = 7, Underwear = 8, Boots = 9, Gloves = 10, Amulet = 11, Ring2 = 12, Instrument = 16, CampBody = 17, CampShoes = 18;

    public static string Label(int slot) => slot switch
    {
        Helmet => "Helmet",
        Armour => "Armour",
        Cloak => "Cloak",
        MeleeMain => "Melee main hand",
        MeleeOff => "Melee off hand",
        RangedMain => "Ranged main hand",
        RangedOff => "Ranged off hand",
        Ring1 => "Ring 1",
        Ring2 => "Ring 2",
        Boots => "Boots",
        Gloves => "Gloves",
        Amulet => "Amulet",
        Instrument => "Instrument",
        Underwear => "Underwear",
        CampBody => "Camp clothes",
        CampShoes => "Camp shoes",
        _ => "Slot " + slot
    };

    /// <summary>The fixed slot for a gear-set slot, or null for slots that need a rule (rings, hands).</summary>
    public static int? Fixed(string gearSlot) => gearSlot switch
    {
        "helmet" => Helmet,
        "armour" => Armour,
        "cloak" => Cloak,
        "boots" => Boots,
        "gloves" => Gloves,
        "amulet" => Amulet,
        _ => null
    };
}

/// <summary>One item to be equipped, as queued from a gear set.</summary>
public sealed class EquipRequest
{
    public required int Index { get; init; }
    public required string GearSlot { get; init; }
    public string Template { get; init; } = "";
    public string Stats { get; init; } = "";
    public required string Name { get; init; }
}

/// <summary>The character facts the plan needs.</summary>
public sealed class EquipCharacter
{
    public required string Name { get; init; }
    public string Race { get; init; } = "";
    public List<CharacterClass> Classes { get; init; } = new();
    public List<string> Feats { get; init; } = new();
    public bool HasInventories { get; init; } = true;
    public bool Shapeshifted { get; init; }
    public List<WornItem> Worn { get; init; } = new();
    public bool HasFeat(string name) => Feats.Any(f => f.Replace(" ", "").Equals(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
}

public enum EquipOutcome { Equip, KeepInBags }

public sealed class EquipDecision
{
    public required EquipRequest Request { get; init; }
    public EquipOutcome Outcome { get; set; }
    public int Slot { get; set; } = -1;
    public WornItem? TakesOff { get; set; }
    /// <summary>Why the item stays in the bags (empty when it is equipped).</summary>
    public string Reason { get; set; } = "";
    /// <summary>A short note for the item in the bags, such as "Equip this one in game to get its extra spell slot".</summary>
    public string BagNote { get; set; } = "";
    public EquipItemInfo? Info { get; set; }
}

public sealed class EquipRemoval
{
    public required WornItem Item { get; init; }
    public required string Reason { get; init; }
}

public sealed class EquipPlan
{
    public required string Character { get; init; }
    public List<EquipDecision> Decisions { get; } = new();
    /// <summary>Worn items that come off because of a hand rule (for example a shield under a two-handed weapon).</summary>
    public List<EquipRemoval> ExtraRemovals { get; } = new();
    public List<string> ProficiencyWarnings { get; } = new();
    public List<string> Notes { get; } = new();

    public IEnumerable<EquipDecision> Equipped => Decisions.Where(d => d.Outcome == EquipOutcome.Equip).OrderBy(d => d.Slot);
    public IEnumerable<EquipDecision> InBags => Decisions.Where(d => d.Outcome == EquipOutcome.KeepInBags);

    /// <summary>One line per slot: what goes on, what comes off, then anything left in the bags and why.</summary>
    public List<string> PreviewLines()
    {
        var lines = new List<string>();
        var bySlot = new SortedDictionary<int, List<string>>();
        foreach (var d in Equipped)
        {
            string text = EquipSlots.Label(d.Slot) + ": puts on " + d.Request.Name
                + (d.TakesOff != null ? "; takes off " + d.TakesOff.Name + " (goes to " + Character + "'s bags)" : " (slot was empty)");
            bySlot.GetOrAdd(d.Slot).Add(text);
        }
        foreach (var r in ExtraRemovals)
            bySlot.GetOrAdd(r.Item.Slot).Add(EquipSlots.Label(r.Item.Slot) + ": takes off " + r.Item.Name + " (goes to " + Character + "'s bags). " + r.Reason);
        foreach (var pair in bySlot) lines.AddRange(pair.Value);
        foreach (var d in InBags)
            lines.Add("Stays in the bags: " + d.Request.Name + ". " + d.Reason);
        return lines;
    }
}

internal static class DictionaryExtensions
{
    public static List<string> GetOrAdd(this SortedDictionary<int, List<string>> map, int key)
    {
        if (!map.TryGetValue(key, out var list)) { list = new List<string>(); map[key] = list; }
        return list;
    }
}

/// <summary>
/// Decides where each gear-set item goes when "Equip it for me" is ticked. Placement only: the
/// game rebuilds scores, hit points, item spells, weapon actions and most resources on load
/// (measured with "Gear Bonus Test - Worn"), but not resources that an item only grants at a long
/// rest, such as the Shield of Devotion's extra spell slot. Those items stay in the bags.
/// </summary>
public static class GearEquipPlanner
{
    public const string SpellSlotNote = "Equip this one in game to get its extra spell slot.";

    /// <param name="keepTemplates">Templates of this set's items the character already wears and that are not being added;
    /// a ring slot holding one of them is not used for another ring.</param>
    public static EquipPlan Plan(EquipCharacter character, IReadOnlyList<EquipRequest> requests, IReadOnlyCollection<string>? keepTemplates = null)
    {
        var plan = new EquipPlan { Character = character.Name };
        var worn = character.Worn.GroupBy(w => w.Slot).ToDictionary(g => g.Key, g => g.First());
        WornItem? Worn(int slot) => worn.GetValueOrDefault(slot);
        EquipItemInfo? InfoOf(WornItem? w) => w == null ? null : GearEquipData.Find(w.Stats, w.Template);
        void Bags(EquipDecision d, string reason, string note = "") { d.Outcome = EquipOutcome.KeepInBags; d.Slot = -1; d.TakesOff = null; d.Reason = reason; d.BagNote = note; }
        void Put(EquipDecision d, int slot) { d.Outcome = EquipOutcome.Equip; d.Slot = slot; d.TakesOff = Worn(slot); }

        var bySlot = new Dictionary<string, EquipDecision>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in requests)
        {
            var d = new EquipDecision { Request = r, Outcome = EquipOutcome.KeepInBags, Info = GearEquipData.Find(r.Stats, r.Template) };
            plan.Decisions.Add(d);
            if (!character.HasInventories) { Bags(d, "The editor couldn't find " + character.Name + "'s equipment and bags, so nothing is equipped."); continue; }
            if (character.Shapeshifted) { Bags(d, character.Name + " is shapeshifted in this save (for example Wild Shape or a disguise), so nothing is equipped."); continue; }
            var info = d.Info;
            if (info == null) { Bags(d, "The editor has no slot data for this item from the game's stat files, so it isn't equipped."); continue; }
            if (info.GrantsSpellSlot)
            {
                Bags(d, "It gives an extra spell slot, which the game only adds when the item is equipped in game or after a long rest, not when a save loads.", SpellSlotNote);
                continue;
            }
            if (info.DeferredResources.Count > 0)
            {
                string res = info.DeferredResources[0];
                Bags(d, "It gives an extra " + res + ", which the game only adds at a long rest, not when a save loads.", "Equip this one in game to get its extra " + res + ".");
                continue;
            }
            if (!Fits(r.GearSlot, info, out string why)) { Bags(d, why); continue; }
            if (bySlot.ContainsKey(r.GearSlot)) { Bags(d, "Another item is already being equipped in that slot."); continue; }
            bySlot[r.GearSlot] = d;
        }

        // Fixed slots.
        foreach (var (gear, d) in bySlot)
            if (EquipSlots.Fixed(gear) is int slot) Put(d, slot);

        bool dualWielder = character.HasFeat("Dual Wielder");
        bool DualOk(EquipItemInfo m, EquipItemInfo o) => !m.IsTwoHanded && !o.IsTwoHanded && (dualWielder || (m.IsLight && o.IsLight));
        const string DualRule = "both weapons need the Light property unless the character has the Dual Wielder feat";

        // Melee hands.
        HandPair(bySlot.GetValueOrDefault("meleeMain"), bySlot.GetValueOrDefault("meleeOff"), EquipSlots.MeleeMain, EquipSlots.MeleeOff, melee: true);
        // Ranged hands.
        HandPair(bySlot.GetValueOrDefault("ranged"), bySlot.GetValueOrDefault("rangedOff"), EquipSlots.RangedMain, EquipSlots.RangedOff, melee: false);

        void HandPair(EquipDecision? main, EquipDecision? off, int mainSlot, int offSlot, bool melee)
        {
            var curMain = Worn(mainSlot);
            var curOff = Worn(offSlot);
            var curOffInfo = InfoOf(curOff);
            if (main != null)
            {
                Put(main, mainSlot);
                if (main.Info!.IsTwoHanded)
                {
                    if (off != null) Bags(off, main.Request.Name + " is two-handed, so " + off.Request.Name + " can't go in the off hand.");
                    if (curOff != null) plan.ExtraRemovals.Add(new EquipRemoval { Item = curOff, Reason = main.Request.Name + " is two-handed." });
                    return;
                }
            }
            if (off != null)
            {
                var oi = off.Info!;
                bool mainEquipped = main != null && main.Outcome == EquipOutcome.Equip;
                string mainName = mainEquipped ? main!.Request.Name : curMain?.Name ?? "";
                EquipItemInfo? effMain = mainEquipped ? main!.Info : InfoOf(curMain);
                bool hasMain = mainEquipped || curMain != null;
                if (melee && oi.IsShield)
                {
                    if (!hasMain) Put(off, offSlot);
                    else if (effMain == null) Bags(off, "The editor can't tell whether " + mainName + " in the main hand is two-handed, so the shield isn't equipped.");
                    else if (effMain.IsTwoHanded) Bags(off, mainName + " is two-handed, so the shield can't be equipped with it.");
                    else Put(off, offSlot);
                }
                else if (oi.IsShield) Bags(off, "A shield can't go in the ranged off hand.");
                else if (oi.IsTwoHanded) Bags(off, off.Request.Name + " is two-handed, so it can't go in the off hand.");
                else if (!hasMain) Bags(off, "An off-hand weapon needs a weapon in the main hand first.");
                else if (effMain == null) Bags(off, "The editor can't tell whether " + mainName + " in the main hand can be dual wielded, so it isn't equipped.");
                else if (!DualOk(effMain, oi)) Bags(off, off.Request.Name + " can't be dual wielded with " + mainName + ": " + DualRule + ".");
                else Put(off, offSlot);
            }
            // A new one-handed main weapon next to what already sits in the off hand.
            if (main != null && main.Outcome == EquipOutcome.Equip && (off == null || off.Outcome != EquipOutcome.Equip) && curOff != null)
            {
                if (curOffInfo == null)
                    Bags(main, "The editor can't tell whether " + curOff.Name + " in the off hand can stay with it, so nothing in that hand is changed.");
                else if (curOffInfo.IsWeapon && !DualOk(main.Info!, curOffInfo))
                    plan.ExtraRemovals.Add(new EquipRemoval { Item = curOff, Reason = curOff.Name + " can't be dual wielded with " + main.Request.Name + ": " + DualRule + "." });
            }
        }

        // Rings: keep a worn ring from this set in place, and use the other slot.
        var keep = new HashSet<string>(keepTemplates ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var free = new List<int> { EquipSlots.Ring1, EquipSlots.Ring2 };
        foreach (int s in new[] { EquipSlots.Ring1, EquipSlots.Ring2 })
            if (Worn(s) is { } w && w.Template.Length > 0 && keep.Contains(w.Template)) free.Remove(s);
        foreach (var (gear, natural) in new[] { ("ring1", EquipSlots.Ring1), ("ring2", EquipSlots.Ring2) })
        {
            if (!bySlot.TryGetValue(gear, out var d)) continue;
            if (free.Contains(natural)) { Put(d, natural); free.Remove(natural); }
            else if (free.Count > 0) { Put(d, free[0]); free.RemoveAt(0); }
            else Bags(d, "Both ring slots already hold rings from this set, so it isn't equipped.");
        }

        // Proficiency: against everything the character will be wearing.
        var finalWorn = new Dictionary<int, EquipItemInfo?>();
        foreach (var w in character.Worn) finalWorn[w.Slot] = InfoOf(w);
        foreach (var r in plan.ExtraRemovals) finalWorn.Remove(r.Item.Slot);
        foreach (var d in plan.Equipped) finalWorn[d.Slot] = d.Info;
        foreach (var d in plan.Equipped)
        {
            var grants = finalWorn.Where(p => p.Key != d.Slot && p.Value != null).SelectMany(p => p.Value!.GrantsProficiency);
            var result = EquipProficiency.Check(character.Name, character.Race, character.Classes, character.Feats, d.Info!, d.Request.Name, grants);
            if (result != null) plan.ProficiencyWarnings.Add(result.Message);
        }
        return plan;
    }

    private static bool Fits(string gearSlot, EquipItemInfo info, out string why)
    {
        why = "";
        string slot = info.Slot;
        bool ok = gearSlot switch
        {
            "helmet" => slot == "Helmet",
            "armour" => slot == "Breast",
            "cloak" => slot == "Cloak",
            "boots" => slot == "Boots",
            "gloves" => slot == "Gloves",
            "amulet" => slot == "Amulet",
            "ring1" or "ring2" => slot == "Ring",
            "meleeMain" => info.IsMeleeWeapon,
            "meleeOff" => info.IsShield || info.IsMeleeWeapon,
            "ranged" => info.IsRangedWeapon,
            "rangedOff" => info.IsRangedWeapon,
            _ => false
        };
        if (!ok)
            why = gearSlot is "helmet" or "armour" or "cloak" or "boots" or "gloves" or "amulet" or "ring1" or "ring2" or "meleeMain" or "meleeOff" or "ranged" or "rangedOff"
                ? "The game's stat data puts this item in a different slot (" + (slot.Length == 0 ? "none" : slot) + "), so it isn't equipped."
                : "The editor doesn't equip this kind of slot (" + gearSlot + "), so it stays in the bags.";
        return ok;
    }
}
