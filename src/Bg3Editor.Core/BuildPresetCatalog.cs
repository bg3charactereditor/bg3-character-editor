using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bg3Editor.Core;

// Build presets: the most popular builds for each starting class (embedded BuildPresets.json, made by
// tools/gen-build-presets.py from the build research; sources and credits in docs/BUILD-PRESETS.md).

public sealed class BuildPresetPick
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    /// <summary>True for a pick the guide does not name, filled in by the research (shown with a "suggested" tag).</summary>
    [JsonPropertyName("suggested")] public bool Suggested { get; set; }
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}

public sealed class BuildPresetFeat
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
}

public sealed class BuildPresetLevel
{
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("class")] public string Class { get; set; } = "";
    [JsonPropertyName("classId")] public string ClassId { get; set; } = "";
    [JsonPropertyName("subclass")] public string? Subclass { get; set; }
    [JsonPropertyName("subclassId")] public string? SubclassId { get; set; }
    [JsonPropertyName("feat")] public BuildPresetFeat? Feat { get; set; }
    [JsonPropertyName("featAlternatives")] public List<string> FeatAlternatives { get; set; } = new();
    /// <summary>Ability Improvement: the two picks the guide names; empty when the guide does not name exactly +2.</summary>
    [JsonPropertyName("abilities")] public List<string> Abilities { get; set; } = new();
    [JsonPropertyName("picks")] public List<BuildPresetPick> Picks { get; set; } = new();
    /// <summary>Ability Improvement the guide does not spell out: the suggested two picks and why.</summary>
    [JsonPropertyName("suggestedAbilities")] public List<string> SuggestedAbilities { get; set; } = new();
    [JsonPropertyName("suggestedReason")] public string SuggestedReason { get; set; } = "";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("respecNote")] public string? RespecNote { get; set; }
}

public sealed class BuildPresetClassLevels
{
    [JsonPropertyName("class")] public string Class { get; set; } = "";
    [JsonPropertyName("levels")] public int Levels { get; set; }
}

public sealed class BuildPresetSubclass
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
}

public sealed class BuildPresetLeftOut
{
    [JsonPropertyName("act")] public int Act { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}

public sealed class BuildPreset
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("startingClass")] public string StartingClass { get; set; } = "";
    [JsonPropertyName("startingClassId")] public string StartingClassId { get; set; } = "";
    [JsonPropertyName("rank")] public int Rank { get; set; }
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("popularityNote")] public string PopularityNote { get; set; } = "";
    [JsonPropertyName("classSplit")] public List<BuildPresetClassLevels> ClassSplit { get; set; } = new();
    [JsonPropertyName("subclasses")] public Dictionary<string, BuildPresetSubclass> Subclasses { get; set; } = new();
    [JsonPropertyName("race")] public string Race { get; set; } = "";
    /// <summary>Set when the guide's point buy was not a valid 27-point spread and the nearest valid one is suggested instead.</summary>
    [JsonPropertyName("pointBuySuggested")] public string PointBuySuggested { get; set; } = "";

    /// <summary>The race written family-first for the racial-traits lookup ("Wood Half-Elf" becomes "Half-Elf Wood"; notes in brackets dropped).</summary>
    [JsonIgnore]
    public string RaceForLookup
    {
        get
        {
            string r = System.Text.RegularExpressions.Regex.Replace(Race, @"\s*\(.*?\)", "").Trim();
            var words = r.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return words.Length > 1 ? words[^1] + " " + string.Join(" ", words[..^1]) : r;
        }
    }
    [JsonPropertyName("background")] public string Background { get; set; } = "";
    [JsonPropertyName("backgroundId")] public string BackgroundId { get; set; } = "";
    [JsonPropertyName("pointBuy")] public Dictionary<string, int> PointBuy { get; set; } = new();
    [JsonPropertyName("racialBonus")] public Dictionary<string, int> RacialBonus { get; set; } = new();
    [JsonPropertyName("racialBonusInferred")] public bool RacialBonusInferred { get; set; }
    [JsonPropertyName("skills")] public List<string> Skills { get; set; } = new();
    [JsonPropertyName("expertise")] public List<string> Expertise { get; set; } = new();
    [JsonPropertyName("level1ClassIfRespec")] public string Level1ClassIfRespec { get; set; } = "";
    [JsonPropertyName("notes")] public List<string> Notes { get; set; } = new();
    [JsonPropertyName("levels")] public List<BuildPresetLevel> Levels { get; set; } = new();
    [JsonPropertyName("gearSets")] public List<GearStageSet> GearSets { get; set; } = new();
    [JsonPropertyName("gearLeftOut")] public List<BuildPresetLeftOut> GearLeftOut { get; set; } = new();
    [JsonPropertyName("sources")] public List<string> Sources { get; set; } = new();

    public bool IsMulticlass => ClassSplit.Count > 1;
    public string SplitText => string.Join(" / ", ClassSplit.Select(c => c.Class + " " + c.Levels
        + (Subclasses.TryGetValue(c.Class, out var s) ? " (" + s.Name + ")" : "")));
    /// <summary>True when the guide's spread is a real 27-point buy (8-15 each) with a +2/+1 racial bonus. A few guides list final scores instead; those are not written.</summary>
    [JsonIgnore]
    public bool PointBuyValid
    {
        get
        {
            var pb = PointBuyArray;
            int[] cost = { 0, 1, 2, 3, 4, 5, 7, 9 };
            return pb.All(v => v >= 8 && v <= 15) && pb.Sum(v => cost[v - 8]) == 27
                && RacialBonusArray.OrderByDescending(v => v).SequenceEqual(new[] { 2, 1, 0, 0, 0, 0 });
        }
    }

    public int[] PointBuyArray => BuildPresetCatalog.AbilityOrder.Select(a => PointBuy.GetValueOrDefault(a)).ToArray();
    public int[] RacialBonusArray => BuildPresetCatalog.AbilityOrder.Select(a => RacialBonus.GetValueOrDefault(a)).ToArray();
    public int[] StartingScores => BuildPresetCatalog.AbilityOrder.Select(a => PointBuy.GetValueOrDefault(a) + RacialBonus.GetValueOrDefault(a)).ToArray();
    /// <summary>One line for the dropdown: rank, name, and the multiclass split.</summary>
    public string DropdownLabel => "#" + Rank + "  " + Name + (IsMulticlass ? "  ·  " + string.Join(" / ", ClassSplit.Select(c => c.Class + " " + c.Levels)) : "");
    public override string ToString() => DropdownLabel;
}

public sealed class BuildPresetDocument
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("generated")] public string Generated { get; set; } = "";
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("builds")] public List<BuildPreset> Builds { get; set; } = new();
}

public static class BuildPresetCatalog
{
    public static readonly string[] AbilityOrder = { "Strength", "Dexterity", "Constitution", "Intelligence", "Wisdom", "Charisma" };

    /// <summary>Class order for the dropdown groups (the game's class list order).</summary>
    public static readonly string[] ClassOrder =
        { "Barbarian", "Bard", "Cleric", "Druid", "Fighter", "Monk", "Paladin", "Ranger", "Rogue", "Sorcerer", "Warlock", "Wizard" };

    private static readonly Lazy<BuildPresetDocument> Loaded = new(() => LeaveOutRefused(Parse(ReadEmbedded())));

    /// <summary>
    /// Items the editor refuses to add when the game is installed (the item check finds the new copy does not match a carried
    /// item of the same kind, so the whole save is not kept). They are left out of the build gear with the reason; when the guide
    /// names an alternative for that slot, the first alternative takes its place.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> RefusedTemplates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["443b2caf-8d36-42cf-b389-d774229ed18c"] = "the editor refuses to add Bhaalist Armour on a PC with the game installed (the new copy does not match a carried armour's record), so it is left out",
    };

    private static BuildPresetDocument LeaveOutRefused(BuildPresetDocument doc)
    {
        foreach (var b in doc.Builds)
            foreach (var set in b.GearSets)
            {
                for (int i = set.Items.Count - 1; i >= 0; i--)
                {
                    var item = set.Items[i];
                    item.Alternatives?.RemoveAll(a => RefusedTemplates.ContainsKey(a.Template));
                    if (!RefusedTemplates.TryGetValue(item.Template, out var why)) continue;
                    b.GearLeftOut.Add(new BuildPresetLeftOut { Act = set.Act, Name = item.GameName, Reason = why });
                    if (item.Alternatives is { Count: > 0 } alts)
                    {
                        var next = alts[0];
                        next.Alternatives = alts.Skip(1).ToList();
                        set.Items[i] = next;
                    }
                    else set.Items.RemoveAt(i);
                }
            }
        return doc;
    }

    public static BuildPresetDocument Document => Loaded.Value;
    public static IReadOnlyList<BuildPreset> All => Loaded.Value.Builds;

    public static string ReadEmbedded()
    {
        var assembly = typeof(BuildPresetCatalog).Assembly;
        string resource = assembly.GetManifestResourceNames().First(name => name.EndsWith("BuildPresets.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource) ?? throw new SaveFormatException("The build presets could not be read.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static BuildPresetDocument Parse(string json) =>
        JsonSerializer.Deserialize<BuildPresetDocument>(json) ?? throw new SaveFormatException("The build presets could not be read.");

    public static BuildPreset? Find(string idOrName)
    {
        string key = (idOrName ?? "").Trim();
        return All.FirstOrDefault(b => b.Id.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? All.FirstOrDefault(b => b.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The builds grouped by the class they start as, in class order, each group by popularity rank.</summary>
    public static List<(string StartingClass, List<BuildPreset> Builds)> Groups() =>
        All.GroupBy(b => b.StartingClass)
            .OrderBy(g => Array.IndexOf(ClassOrder, g.Key) is int i && i >= 0 ? i : 99).ThenBy(g => g.Key)
            .Select(g => (g.Key, g.OrderBy(b => b.Rank).ToList()))
            .ToList();

    /// <summary>The build as a gear-set build, so the gear-set preview, equip planner and proficiency checks are reused.</summary>
    public static GearBuild ToGearBuild(BuildPreset b)
    {
        var scores = new Dictionary<string, GearAbilityScore>();
        foreach (var a in AbilityOrder)
            scores[a] = new GearAbilityScore { PointBuy = b.PointBuy.GetValueOrDefault(a), BackgroundBonus = b.RacialBonus.GetValueOrDefault(a), Starting = b.PointBuy.GetValueOrDefault(a) + b.RacialBonus.GetValueOrDefault(a) };
        return new GearBuild
        {
            Id = "preset-" + b.Id,
            DisplayName = b.Name,
            Kind = b.IsMulticlass ? "multiclass" : "single",
            Classes = b.ClassSplit.Select(c => c.Class).ToList(),
            Subclasses = b.Subclasses.Values.Select(s => s.Name).ToList(),
            Summary = b.Description,
            StartingAbilityScores = scores,
            GearSets = b.GearSets
        };
    }

    /// <summary>The build's gear as a gear-set document (used by the data tests with GearSetCatalog.Validate).</summary>
    public static GearSetDocument GearDocument() => new()
    {
        SchemaVersion = 2,
        Title = "Build presets gear",
        Builds = All.Select(ToGearBuild).ToList()
    };
}
