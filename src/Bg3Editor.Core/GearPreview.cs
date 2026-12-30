namespace Bg3Editor.Core;

/// <summary>What the selected character has, for the gear preview.</summary>
public sealed class GearCharacterContext
{
    /// <summary>What "Equip it for me" needs: race, classes, feats and the worn items. Null when the save could not be read for it.</summary>
    public EquipCharacter? Equip { get; set; }
    public string Name { get; set; } = "";
    public string ClassName { get; set; } = "";
    public int Level { get; set; }
    public int EntitledLevel { get; set; }
    public int[] BaseAbilities { get; set; } = new int[6];
    public int[] AbilityBonuses { get; set; } = new int[6];
    /// <summary>Templates of items the character carries (including items inside carried bags).</summary>
    public List<string> OwnedTemplates { get; set; } = new();
    /// <summary>Stats ids of items the character carries, used when a template is not known.</summary>
    public List<string> OwnedStats { get; set; } = new();
    /// <summary>Display names of carried items.</summary>
    public List<string> OwnedNames { get; set; } = new();
    /// <summary>Templates already queued for this character.</summary>
    public List<string> QueuedTemplates { get; set; } = new();
    /// <summary>A level already typed in the level box but not saved, if different from the shown level.</summary>
    public int? PendingLevel { get; set; }
    public int ShownLevel => Math.Max(Level, EntitledLevel);
}

public sealed class GearChoice
{
    public required GearItem Item { get; init; }
    public required int Rank { get; init; } // 0 = top pick
    public string Label
    {
        get
        {
            string text = Item.GameName;
            if (!string.IsNullOrEmpty(RarityTag)) text += " (" + RarityTag + ")";
            if (Rank > 0) text += "  (option " + (Rank + 1) + ")";
            if (Item.IsBeyondStage || Item.ActFound > 0 && BeyondAct > 0 && Item.ActFound > BeyondAct) text += "  ·  normally Act " + Item.ActFound;
            return text;
        }
    }
    public int BeyondAct { get; init; }
    /// <summary>Set when another option in the same slot has the same name, so the rarity tells them apart.</summary>
    public string RarityTag { get; set; } = "";
}

public sealed class GearPreviewRow
{
    public string Slot { get; set; } = "";
    public string SlotLabel { get; set; } = "";
    public bool Consumable { get; set; }
    public bool Empty { get; set; }
    public List<GearChoice> Choices { get; set; } = new();
    public int SelectedIndex { get; set; }
    public bool Checked { get; set; }
    public bool Available { get; set; } = true;
    public List<string> Notes { get; set; } = new();
    public GearItem? Selected => Choices.Count == 0 ? null : Choices[Math.Clamp(SelectedIndex, 0, Choices.Count - 1)].Item;
}

public sealed class GearPreview
{
    public required GearBuild Build { get; init; }
    public required GearStageSet Set { get; init; }
    public List<GearPreviewRow> Rows { get; } = new();
    public List<string> Messages { get; } = new();
    public bool OnlyThisActOrEarlier { get; set; }
}

/// <summary>Builds the preview rows and keeps their notes and ticks up to date as choices change.</summary>
public static class GearPreviewBuilder
{
    private static readonly Lazy<Dictionary<string, CatalogItem>> Library = new(() =>
    {
        var map = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in BuiltInItemCatalog.All) map.TryAdd(item.Template, item);
        return map;
    });

    public static CatalogItem? LibraryItem(string template) => Library.Value.GetValueOrDefault(template ?? "");

    public static GearPreview Build(GearBuild build, GearStageSet set, GearCharacterContext? character)
    {
        var preview = new GearPreview { Build = build, Set = set };
        int order(string slot) { int i = Array.IndexOf(GearSetCatalog.SlotOrder, slot); return i < 0 ? 99 : i; }
        var filled = set.Items.OrderBy(i => order(i.Slot)).ToList();
        var slots = filled.Select(i => i.Slot).Concat(set.EmptySlots).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(order).ToList();
        foreach (var slot in slots)
        {
            var top = filled.FirstOrDefault(i => i.Slot.Equals(slot, StringComparison.OrdinalIgnoreCase));
            if (top == null)
            {
                preview.Rows.Add(new GearPreviewRow { Slot = slot, SlotLabel = GearSetCatalog.SlotLabel(slot), Empty = true });
                continue;
            }
            preview.Rows.Add(MakeRow(top, slot, set.Act, false));
        }
        foreach (var c in set.OptionalConsumables)
            preview.Rows.Add(MakeRow(c, "consumable", set.Act, true));
        Refresh(preview, character, resetTicks: true);
        return preview;
    }

    private static bool IsActOnlyNote(string note, int act) =>
        note.TrimEnd('.').Equals("Normally found in Act " + act, StringComparison.OrdinalIgnoreCase);

    /// <summary>"VeryRare" -> "Very rare", for display.</summary>
    public static string RarityDisplay(string rarity)
    {
        string t = RarityText(rarity);
        return t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t[1..];
    }

    public static string RarityText(string rarity) => rarity switch
    {
        "VeryRare" => "very rare",
        "Very Rare" => "very rare",
        _ => (rarity ?? "").ToLowerInvariant()
    };

    private static GearPreviewRow MakeRow(GearItem top, string slot, int act, bool consumable)
    {
        var row = new GearPreviewRow { Slot = slot, SlotLabel = consumable ? "Consumable (optional)" : GearSetCatalog.SlotLabel(slot), Consumable = consumable };
        row.Choices.Add(new GearChoice { Item = top, Rank = 0, BeyondAct = act });
        int rank = 1;
        foreach (var alt in top.Alternatives ?? new List<GearItem>())
            row.Choices.Add(new GearChoice { Item = alt, Rank = rank++, BeyondAct = act });
        // Two versions of one item (for example the rare and very rare Sentient Amulet) are told apart by rarity.
        foreach (var group in row.Choices.GroupBy(c => c.Item.GameName, StringComparer.OrdinalIgnoreCase))
            if (group.Select(c => c.Item.Template).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                foreach (var c in group)
                    c.RarityTag = RarityText(c.Item.Rarity);
        return row;
    }

    /// <summary>Choices shown for a row, honouring the "only this act or earlier" filter. The chosen one is always kept.</summary>
    public static List<GearChoice> VisibleChoices(GearPreview preview, GearPreviewRow row)
    {
        if (!preview.OnlyThisActOrEarlier) return row.Choices;
        return row.Choices.Where((c, i) => i == row.SelectedIndex || !(c.Item.IsBeyondStage || c.Item.ActFound > preview.Set.Act)).ToList();
    }

    public static void Choose(GearPreview preview, GearPreviewRow row, GearItem item, GearCharacterContext? character)
    {
        int index = row.Choices.FindIndex(c => ReferenceEquals(c.Item, item));
        if (index < 0) index = row.Choices.FindIndex(c => c.Item.Template.Equals(item.Template, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        row.SelectedIndex = index;
        // The new choice gets its own default tick: unticked when already owned or queued, or a consumable.
        var chosen = row.Selected!;
        row.Checked = LibraryItem(chosen.Template) != null && !row.Consumable
            && OwnedCount(character, chosen) == 0
            && !(character?.QueuedTemplates.Any(t => t.Equals(chosen.Template, StringComparison.OrdinalIgnoreCase)) ?? false);
        Refresh(preview, character, resetTicks: false);
    }

    public static void BackToTopPicks(GearPreview preview, GearCharacterContext? character)
    {
        foreach (var row in preview.Rows) row.SelectedIndex = 0;
        Refresh(preview, character, resetTicks: true);
    }

    public static bool Owns(GearCharacterContext? c, GearItem item)
    {
        if (c == null) return false;
        if (c.OwnedTemplates.Any(t => t.Equals(item.Template, StringComparison.OrdinalIgnoreCase))) return true;
        // Stats-only match is used only when the stats id belongs to one library item, so a shared stats id
        // such as WPN_Dagger does not mark unrelated items as owned.
        if (c.OwnedStats.Count > 0 && Library.Value.Values.Count(l => l.Stats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase)) == 1
            && c.OwnedStats.Any(s => s.Equals(item.Stats, StringComparison.OrdinalIgnoreCase))) return true;
        return false;
    }

    public static int OwnedCount(GearCharacterContext? c, GearItem item)
    {
        if (c == null) return 0;
        int n = c.OwnedTemplates.Count(t => t.Equals(item.Template, StringComparison.OrdinalIgnoreCase));
        if (n == 0 && Owns(c, item)) n = c.OwnedStats.Count(s => s.Equals(item.Stats, StringComparison.OrdinalIgnoreCase));
        return n;
    }

    public static void Refresh(GearPreview preview, GearCharacterContext? character, bool resetTicks)
    {
        preview.Messages.Clear();
        var rows = preview.Rows.Where(r => !r.Empty).ToList();

        foreach (var row in rows)
        {
            var item = row.Selected!;
            row.Available = LibraryItem(item.Template) != null;
        }

        // Two-handed main weapon while an off hand is ticked: untick the off hand with a note.
        var main = rows.FirstOrDefault(r => r.Slot == "meleeMain");
        var off = rows.FirstOrDefault(r => r.Slot == "meleeOff");
        bool mainTwoHanded = main?.Selected?.IsTwoHanded == true && main.Checked;
        if (resetTicks)
        {
            foreach (var row in rows)
            {
                var item = row.Selected!;
                row.Checked = row.Available && !row.Consumable;
                if (row.Checked && OwnedCount(character, item) > 0) row.Checked = false;
                if (row.Checked && character != null && character.QueuedTemplates.Any(t => t.Equals(item.Template, StringComparison.OrdinalIgnoreCase))) row.Checked = false;
            }
            if (main?.Selected?.IsTwoHanded == true && off != null) off.Checked = false;
        }
        else if (mainTwoHanded && off != null && off.Checked)
        {
            off.Checked = false;
            preview.Messages.Add(off.Selected!.GameName + " was unticked because " + main!.Selected!.GameName + " is two-handed.");
        }

        // Copies of the same item across rows: allowed (the editor makes them), counted so owned copies are shared out.
        var usedOwned = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var usedQueued = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var occurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var item = row.Selected!;
            row.Notes.Clear();
            string key = item.Template.ToLowerInvariant();
            occurrences[key] = occurrences.GetValueOrDefault(key) + 1;

            if (!row.Available) row.Notes.Add("Not in the item library, so it cannot be added.");
            if (!string.IsNullOrWhiteSpace(item.Reason)) row.Notes.Add(item.Reason.Trim());
            bool laterAct = item.IsBeyondStage || item.ActFound > preview.Set.Act;
            if (laterAct)
                row.Notes.Add("Normally found in Act " + item.ActFound + ", later than this stage. The editor makes the item, so it can still be added.");
            string quest = (item.QuestNote ?? "").Trim();
            if (quest.Length > 0) row.Notes.Add(quest);
            string note = (item.Note ?? "").Trim();
            // The data repeats "Normally found in Act N." on later-act options; the line above already says it.
            if (note.Length > 0 && !(laterAct && IsActOnlyNote(note, item.ActFound))) row.Notes.Add(note);

            int owned = OwnedCount(character, item);
            int used = usedOwned.GetValueOrDefault(key);
            if (owned > used)
            {
                usedOwned[key] = used + 1;
                row.Notes.Add("Already has one. Tick it to add another; the editor makes items, so duplicates are fine.");
            }
            int queued = character?.QueuedTemplates.Count(t => t.Equals(item.Template, StringComparison.OrdinalIgnoreCase)) ?? 0;
            int usedQ = usedQueued.GetValueOrDefault(key);
            if (queued > usedQ)
            {
                usedQueued[key] = usedQ + 1;
                row.Notes.Add("Already queued for this character.");
            }
            string? prof = ProficiencyNote(character, preview.Build, item);
            if (prof != null) row.Notes.Add(prof);
            if (item.AbilityEffect is { } ae && ae.Kind == "set")
                row.Notes.Add("Sets " + ae.Ability + " to " + ae.Value + " while equipped.");
            if (row.Consumable) row.Notes.Add("Optional consumable" + (item.Amount > 1 ? ", " + item.Amount + " of them" : "") + ". Unticked unless you tick it.");
            if (row.Slot == "meleeOff" && main?.Selected?.IsTwoHanded == true)
                row.Notes.Add(main.Selected.GameName + " is two-handed, so the off hand is left unticked.");
        }
    }

    // Armour and weapon proficiencies by class (base game). Race proficiencies are not read, so a note never blocks adding.
    private static readonly Dictionary<string, string[]> ClassProficiency = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Barbarian"] = new[] { "LightArmor", "MediumArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Bard"] = new[] { "LightArmor", "SimpleWeapons", "HandCrossbows", "Longswords", "Rapiers", "Shortswords" },
        ["Cleric"] = new[] { "LightArmor", "MediumArmor", "Shields", "SimpleWeapons" },
        ["Druid"] = new[] { "LightArmor", "MediumArmor", "Shields", "Clubs", "Daggers", "Javelins", "Maces", "Quarterstaffs", "Scimitars", "Sickles", "Spears" },
        ["Fighter"] = new[] { "LightArmor", "MediumArmor", "HeavyArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Monk"] = new[] { "SimpleWeapons", "Shortswords" },
        ["Paladin"] = new[] { "LightArmor", "MediumArmor", "HeavyArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Ranger"] = new[] { "LightArmor", "MediumArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Rogue"] = new[] { "LightArmor", "SimpleWeapons", "HandCrossbows", "Longswords", "Rapiers", "Shortswords" },
        ["Sorcerer"] = new[] { "Daggers", "Quarterstaffs", "LightCrossbows" },
        ["Warlock"] = new[] { "LightArmor", "SimpleWeapons" },
        ["Wizard"] = new[] { "Daggers", "Quarterstaffs", "LightCrossbows" },
    };

    public static List<string> ClassesOf(string? className) =>
        (className ?? "").Split(new[] { '/', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.Split(' ')[0]).Where(c => ClassProficiency.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Advisory note when none of the character's classes (or, if unknown, the build's classes) is proficient.</summary>
    public static string? ProficiencyNote(GearCharacterContext? character, GearBuild build, GearItem item)
    {
        string group = item.ProficiencyGroup ?? "";
        if (item.Shield == true && !group.Contains("Shields")) group = (group + ";Shields").Trim(';');
        if (string.IsNullOrWhiteSpace(group)) return null;
        var needed = group.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var classes = ClassesOf(character?.ClassName);
        string who = "This character";
        if (classes.Count == 0)
        {
            classes = build.Classes.Where(c => ClassProficiency.ContainsKey(c)).ToList();
            who = "A " + string.Join("/", build.Classes);
            if (classes.Count == 0) return null;
        }
        bool proficient = classes.Any(c => needed.Any(n => ClassProficiency[c].Contains(n, StringComparer.OrdinalIgnoreCase)));
        if (proficient) return null;
        string what = needed[0] switch
        {
            "HeavyArmor" => "heavy armour",
            "MediumArmor" => "medium armour",
            "LightArmor" => "light armour",
            "Shields" => "shields",
            _ => needed[0].Replace("Crossbows", " crossbows").ToLowerInvariant()
        };
        return who + " may not be proficient with " + what + " (race or feat proficiencies are not checked). It can still be added.";
    }

    /// <summary>The additions for the checked rows, in the same form the normal Add selected items path creates.</summary>
    public static List<ItemAddition> CheckedAdditions(GearPreview preview)
    {
        var list = new List<ItemAddition>();
        foreach (var row in preview.Rows.Where(r => !r.Empty && r.Checked && r.Available))
        {
            var item = row.Selected!;
            var lib = LibraryItem(item.Template);
            int copies = row.Consumable ? 1 : Math.Max(1, item.Amount);
            for (int i = 0; i < copies; i++)
                list.Add(new ItemAddition
                {
                    Stats = lib?.Stats ?? item.Stats,
                    Template = item.Template,
                    DisplayName = lib?.DisplayName ?? item.LibraryName,
                    Amount = row.Consumable ? Math.Max(1, item.Amount) : 1
                });
        }
        return list;
    }
}
