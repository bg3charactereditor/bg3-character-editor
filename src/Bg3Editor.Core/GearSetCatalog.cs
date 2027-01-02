using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bg3Editor.Core;

// Build gear sets. Data comes from the embedded GearSets.json.

public sealed class GearAbilityScore
{
    [JsonPropertyName("starting")] public int Starting { get; set; }
    [JsonPropertyName("pointBuy")] public int PointBuy { get; set; }
    [JsonPropertyName("backgroundBonus")] public int BackgroundBonus { get; set; }
}

public sealed class GearFeat
{
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("feat")] public string Feat { get; set; } = "";
}

public sealed class GearAbilityEffect
{
    [JsonPropertyName("ability")] public string Ability { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("value")] public int Value { get; set; }
}

public sealed class GearItem
{
    [JsonPropertyName("slot")] public string Slot { get; set; } = "";
    [JsonPropertyName("slotLabel")] public string SlotLabel { get; set; } = "";
    [JsonPropertyName("gameName")] public string GameName { get; set; } = "";
    [JsonPropertyName("libraryName")] public string LibraryName { get; set; } = "";
    [JsonPropertyName("template")] public string Template { get; set; } = "";
    [JsonPropertyName("stats")] public string Stats { get; set; } = "";
    [JsonPropertyName("librarySlot")] public string LibrarySlot { get; set; } = "";
    [JsonPropertyName("proficiencyGroup")] public string ProficiencyGroup { get; set; } = "";
    [JsonPropertyName("armorType")] public string ArmorType { get; set; } = "";
    [JsonPropertyName("rarity")] public string Rarity { get; set; } = "";
    [JsonPropertyName("actFound")] public int ActFound { get; set; }
    [JsonPropertyName("amount")] public int Amount { get; set; } = 1;
    [JsonPropertyName("optional")] public bool Optional { get; set; }
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("wiki")] public string Wiki { get; set; } = "";
    [JsonPropertyName("questNote")] public string? QuestNote { get; set; }
    [JsonPropertyName("libraryNote")] public string? LibraryNote { get; set; }
    [JsonPropertyName("abilityEffect")] public GearAbilityEffect? AbilityEffect { get; set; }
    [JsonPropertyName("shield")] public bool? Shield { get; set; }
    [JsonPropertyName("twoHanded")] public bool? TwoHanded { get; set; }
    /// <summary>v2: this option is normally found in a later act than the stage.</summary>
    [JsonPropertyName("beyondStage")] public bool? BeyondStage { get; set; }
    /// <summary>v2: 0 to 4 ranked alternatives for this slot. Only on the top pick.</summary>
    [JsonPropertyName("alternatives")] public List<GearItem>? Alternatives { get; set; }

    [JsonIgnore] public bool IsTwoHanded => TwoHanded == true;
    [JsonIgnore] public bool IsBeyondStage => BeyondStage == true;
}

public sealed class GearStageSet
{
    [JsonPropertyName("stage")] public string Stage { get; set; } = "";
    [JsonPropertyName("stageLabel")] public string StageLabel { get; set; } = "";
    [JsonPropertyName("act")] public int Act { get; set; }
    [JsonPropertyName("suggestedLevel")] public int SuggestedLevel { get; set; }
    [JsonPropertyName("levelSplit")] public string LevelSplit { get; set; } = "";
    [JsonPropertyName("items")] public List<GearItem> Items { get; set; } = new();
    [JsonPropertyName("emptySlots")] public List<string> EmptySlots { get; set; } = new();
    [JsonPropertyName("optionalConsumables")] public List<GearItem> OptionalConsumables { get; set; } = new();
}

public sealed class GearBuild
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("displayName")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("classes")] public List<string> Classes { get; set; } = new();
    [JsonPropertyName("subclasses")] public List<string> Subclasses { get; set; } = new();
    [JsonPropertyName("summary")] public string Summary { get; set; } = "";
    [JsonPropertyName("recommendedForCompanions")] public List<string> RecommendedForCompanions { get; set; } = new();
    [JsonPropertyName("startingAbilityScores")] public Dictionary<string, GearAbilityScore> StartingAbilityScores { get; set; } = new();
    [JsonPropertyName("levelSplit")] public Dictionary<string, string> LevelSplit { get; set; } = new();
    [JsonPropertyName("feats")] public List<GearFeat> Feats { get; set; } = new();
    [JsonPropertyName("guidanceOnly")] public string GuidanceOnly { get; set; } = "";
    [JsonPropertyName("abilityScoreGearInteraction")] public List<string> AbilityScoreGearInteraction { get; set; } = new();
    [JsonPropertyName("gearSets")] public List<GearStageSet> GearSets { get; set; } = new();
    [JsonPropertyName("gearNotes")] public string GearNotes { get; set; } = "";

    public GearStageSet? Set(string stage) =>
        GearSets.FirstOrDefault(s => s.Stage.Equals(stage, StringComparison.OrdinalIgnoreCase));
}

public sealed class GearStageInfo
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("act")] public int Act { get; set; }
    [JsonPropertyName("suggestedLevel")] public int SuggestedLevel { get; set; }
}

public sealed class GearCompanion
{
    [JsonPropertyName("companion")] public string Companion { get; set; } = "";
    [JsonPropertyName("buildId")] public string BuildId { get; set; } = "";
    [JsonPropertyName("alternatives")] public List<string> Alternatives { get; set; } = new();
    [JsonPropertyName("note")] public string Note { get; set; } = "";
}

public sealed class GearSetDocument
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; }
    [JsonPropertyName("dataVersion")] public string DataVersion { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("stages")] public List<GearStageInfo> Stages { get; set; } = new();
    [JsonPropertyName("builds")] public List<GearBuild> Builds { get; set; } = new();
    [JsonPropertyName("companions")] public List<GearCompanion> Companions { get; set; } = new();
}

/// <summary>Loads and validates the build gear sets against the built-in item library.</summary>
public static class GearSetCatalog
{
    public static readonly string[] SlotOrder =
        { "helmet", "cloak", "armour", "gloves", "boots", "amulet", "ring1", "ring2", "meleeMain", "meleeOff", "ranged", "rangedOff" };

    public static readonly string[] AbilityOrder = { "Strength", "Dexterity", "Constitution", "Intelligence", "Wisdom", "Charisma" };

    private static readonly Dictionary<string, string[]> LibrarySlots = new(StringComparer.OrdinalIgnoreCase)
    {
        ["helmet"] = new[] { "Helmet" },
        ["cloak"] = new[] { "Cloak" },
        ["armour"] = new[] { "Breast" },
        ["gloves"] = new[] { "Gloves" },
        ["boots"] = new[] { "Boots" },
        ["amulet"] = new[] { "Amulet" },
        ["ring1"] = new[] { "Ring" },
        ["ring2"] = new[] { "Ring" },
        ["meleeMain"] = new[] { "Melee Main Weapon" },
        ["meleeOff"] = new[] { "Melee Offhand Weapon", "Melee Main Weapon" },
        ["ranged"] = new[] { "Ranged Main Weapon" },
        ["rangedOff"] = new[] { "Ranged Main Weapon" },
    };

    public static string SlotLabel(string slot) => slot switch
    {
        "helmet" => "Helmet",
        "cloak" => "Cloak",
        "armour" => "Armour / clothing",
        "gloves" => "Gloves",
        "boots" => "Boots",
        "amulet" => "Amulet",
        "ring1" => "Ring 1",
        "ring2" => "Ring 2",
        "meleeMain" => "Melee main hand",
        "meleeOff" => "Melee off hand",
        "ranged" => "Ranged",
        "rangedOff" => "Ranged off hand",
        "consumable" => "Consumable (optional)",
        _ => slot
    };

    // The items the editor refuses on purpose.
    private static readonly HashSet<string> RefusedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "arcane harpoon arrow", "wand of fireballs", "broken wand of fireballs", "crooked wand of fireballs",
        "cultist brand", "scalpel", "bibberbang spore pouch", "pacifying spore pouch", "ubiquity key"
    };
    private static readonly HashSet<string> StoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "disintegrating night walkers", "guiding light", "torch of revocation", "deathstalker mantle"
    };

    private static readonly Lazy<(GearSetDocument Doc, List<string> Errors)> Loaded = new(() =>
    {
        var doc = LeaveOutRefused(Parse(ReadEmbedded()));
        return (doc, Validate(doc));
    });

    public static GearSetDocument Document => Loaded.Value.Doc;

    /// <summary>Items the editor refuses to add on a PC with the game installed; left out of the gear sets and build presets, with the reason.</summary>
    public static IReadOnlyDictionary<string, string> RefusedTemplates => BuildPresetCatalog.RefusedTemplates;
    public static IReadOnlyList<string> LoadErrors => Loaded.Value.Errors;

    /// <summary>Leaves refused items out of every gear set: the first alternative takes the slot and carries a note saying why.</summary>
    public static GearSetDocument LeaveOutRefused(GearSetDocument doc)
    {
        foreach (var b in doc.Builds)
            foreach (var set in b.GearSets)
                for (int i = set.Items.Count - 1; i >= 0; i--)
                {
                    var item = set.Items[i];
                    item.Alternatives?.RemoveAll(a => RefusedTemplates.ContainsKey(a.Template));
                    if (!RefusedTemplates.TryGetValue(item.Template, out var why)) continue;
                    if (item.Alternatives is { Count: > 0 } alts)
                    {
                        var next = alts[0];
                        next.Alternatives = alts.Skip(1).ToList();
                        string note = item.GameName + " (the guide's pick) is left out: " + why + "; " + next.GameName + " is the guide's next choice.";
                        next.Note = string.IsNullOrWhiteSpace(next.Note) ? note : note + " " + next.Note;
                        set.Items[i] = next;
                    }
                    else set.Items.RemoveAt(i);
                }
        return doc;
    }

    public static string ReadEmbedded()
    {
        var assembly = typeof(GearSetCatalog).Assembly;
        string resource = assembly.GetManifestResourceNames()
            .First(name => name.EndsWith("GearSets.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new SaveFormatException("The build gear sets could not be read.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static GearSetDocument Parse(string json) =>
        JsonSerializer.Deserialize<GearSetDocument>(json)
        ?? throw new SaveFormatException("The build gear sets are empty.");

    public static GearBuild? FindBuild(string idOrName)
    {
        string key = (idOrName ?? "").Trim();
        return Document.Builds.FirstOrDefault(b => b.Id.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? Document.Builds.FirstOrDefault(b => b.DisplayName.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    public static GearCompanion? CompanionFor(string? characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName)) return null;
        return Document.Companions.FirstOrDefault(c => c.Companion.Equals(characterName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Every item row, including alternatives and optional consumables.</summary>
    public static IEnumerable<(GearBuild Build, GearStageSet Set, GearItem Top, GearItem Item, bool Alternative, bool Consumable)> AllRows(GearSetDocument doc)
    {
        foreach (var b in doc.Builds)
            foreach (var s in b.GearSets)
            {
                foreach (var it in s.Items)
                {
                    yield return (b, s, it, it, false, false);
                    foreach (var alt in it.Alternatives ?? new List<GearItem>())
                        yield return (b, s, it, alt, true, false);
                }
                foreach (var c in s.OptionalConsumables)
                {
                    yield return (b, s, c, c, false, true);
                    foreach (var alt in c.Alternatives ?? new List<GearItem>())
                        yield return (b, s, c, alt, true, true);
                }
            }
    }

    public static List<string> Validate(GearSetDocument doc) => Validate(doc, BuiltInItemCatalog.All);

    public static List<string> Validate(GearSetDocument doc, IReadOnlyList<CatalogItem> library)
    {
        var errors = new List<string>();
        var byTemplate = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in library) byTemplate.TryAdd(item.Template, item);

        if (doc.Builds.Count == 0) errors.Add("no builds");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in doc.Builds)
        {
            if (!ids.Add(b.Id)) errors.Add("duplicate build id " + b.Id);
            foreach (var ability in AbilityOrder)
                if (!b.StartingAbilityScores.ContainsKey(ability))
                    errors.Add(b.Id + ": starting scores missing " + ability);
            if (b.GearSets.Count != 3) errors.Add(b.Id + ": expected 3 stage sets");
            foreach (var set in b.GearSets)
            {
                string where0 = b.Id + " " + set.Stage;
                var slots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var it in set.Items)
                {
                    if (!slots.Add(it.Slot)) errors.Add(where0 + ": slot " + it.Slot + " filled twice");
                    if (it.Alternatives != null && it.Alternatives.Count > 4)
                        errors.Add(where0 + " " + it.Slot + ": more than 4 alternatives");
                    foreach (var alt in it.Alternatives ?? new List<GearItem>())
                        if (!string.IsNullOrEmpty(alt.Slot) && !alt.Slot.Equals(it.Slot, StringComparison.OrdinalIgnoreCase))
                            errors.Add(where0 + " " + it.Slot + ": alternative " + alt.GameName + " is for slot " + alt.Slot);
                }
            }
        }
        foreach (var c in doc.Companions)
            if (!ids.Contains(c.BuildId)) errors.Add("companion " + c.Companion + " points to unknown build " + c.BuildId);

        foreach (var (b, set, top, it, alternative, consumable) in AllRows(doc))
        {
            string where = b.Id + " " + set.Stage + " " + (string.IsNullOrEmpty(it.Slot) ? top.Slot : it.Slot) + " " + it.GameName + (alternative ? " (alternative)" : "");
            if (!byTemplate.TryGetValue(it.Template ?? "", out var lib))
            {
                errors.Add(where + ": template " + it.Template + " not in the built-in library");
                continue;
            }
            if (!string.Equals(lib.Stats, it.Stats, StringComparison.Ordinal))
                errors.Add(where + ": stats " + it.Stats + " != library " + lib.Stats);
            if (!string.IsNullOrEmpty(it.LibraryName) && lib.DisplayName != it.LibraryName)
                errors.Add(where + ": library name " + it.LibraryName + " != " + lib.DisplayName);
            if (ItemCatalogFilter.IsExcluded(lib))
                errors.Add(where + ": left out of the library on purpose");
            if (RefusedNames.Contains(lib.DisplayName) || RefusedNames.Contains(it.GameName))
                errors.Add(where + ": on the refused list");
            if (StoryNames.Contains(lib.DisplayName) || StoryNames.Contains(it.GameName))
                errors.Add(where + ": story item");
            string upper = (lib.Stats + " " + lib.DisplayName).ToUpperInvariant();
            if (upper.Contains("DONOTUSE")) errors.Add(where + ": DONOTUSE entry");
            string slot = string.IsNullOrEmpty(it.Slot) ? top.Slot : it.Slot;
            if (!consumable)
            {
                if (!LibrarySlots.TryGetValue(slot, out var allowed))
                    errors.Add(where + ": unknown slot " + slot);
                else if (!allowed.Contains(lib.Slot, StringComparer.OrdinalIgnoreCase))
                    errors.Add(where + ": library slot " + lib.Slot + " does not fit " + slot);
                if (slot == "meleeOff" && it.IsTwoHanded)
                    errors.Add(where + ": two-handed weapon in off hand");
            }
            int stageAct = set.Act > 0 ? set.Act : set.Stage switch { "early" => 1, "mid" => 2, _ => 3 };
            if (it.ActFound > stageAct && !it.IsBeyondStage)
                errors.Add(where + ": found in act " + it.ActFound + ", later than stage " + set.Stage);
            if (it.IsBeyondStage && it.ActFound <= stageAct)
                errors.Add(where + ": marked beyondStage but found in act " + it.ActFound);
            if (it.Amount < 1 || it.Amount > 9999) errors.Add(where + ": bad amount " + it.Amount);
        }
        return errors;
    }
}
