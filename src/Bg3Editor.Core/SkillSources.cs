using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bg3Editor.Core;

/// <summary>
/// Built-in, offline copy of the vanilla game data the skill sheet needs: skill lists,
/// background skills, race skills and passives that grant a skill. Made by
/// tools/make_skill_sources.py from the game's Backgrounds.lsx, SkillLists.lsx,
/// Progressions.lsx, Races.lsx and Passive.txt.
/// </summary>
public static class SkillSources
{
    public sealed class Entry
    {
        [JsonPropertyName("name")] public string Name { get; init; } = "";
        [JsonPropertyName("passive")] public string Passive { get; init; } = "";
        [JsonPropertyName("skills")] public List<string> Skills { get; init; } = new();
        [JsonPropertyName("proficiency")] public List<string> Proficiency { get; init; } = new();
        [JsonPropertyName("expertise")] public List<string> Expertise { get; init; } = new();
    }

    private sealed class Data
    {
        [JsonPropertyName("skillLists")] public Dictionary<string, Entry> SkillLists { get; init; } = new();
        [JsonPropertyName("backgrounds")] public Dictionary<string, Entry> Backgrounds { get; init; } = new();
        [JsonPropertyName("races")] public Dictionary<string, Entry> Races { get; init; } = new();
        [JsonPropertyName("passives")] public Dictionary<string, Entry> Passives { get; init; } = new();
    }

    private static readonly Lazy<Data> Loaded = new(Load);

    private static Data Load()
    {
        var assembly = typeof(SkillSources).Assembly;
        string resource = assembly.GetManifestResourceNames()
            .First(name => name.EndsWith("SkillSources.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new SaveFormatException("The built-in skill data could not be read.");
        var data = JsonSerializer.Deserialize<Data>(stream)
            ?? throw new SaveFormatException("The built-in skill data is empty.");
        return new Data
        {
            SkillLists = new Dictionary<string, Entry>(data.SkillLists, StringComparer.OrdinalIgnoreCase),
            Backgrounds = new Dictionary<string, Entry>(data.Backgrounds, StringComparer.OrdinalIgnoreCase),
            Races = new Dictionary<string, Entry>(data.Races, StringComparer.OrdinalIgnoreCase),
            Passives = new Dictionary<string, Entry>(data.Passives, StringComparer.OrdinalIgnoreCase)
        };
    }

    /// <summary>The skills a skill list offers, or null when the list is not a base-game list.</summary>
    public static IReadOnlySet<int>? ListSkills(string listId) =>
        Loaded.Value.SkillLists.TryGetValue(listId, out var list) ? ToSet(list.Skills) : null;

    public static string ListName(string listId) =>
        Loaded.Value.SkillLists.TryGetValue(listId, out var list) ? list.Name : "";

    public static Entry? Background(string id) =>
        Loaded.Value.Backgrounds.TryGetValue(id, out var entry) ? entry : null;

    public static Entry? Race(string id) =>
        Loaded.Value.Races.TryGetValue(id, out var entry) ? entry : null;

    public static Entry? Passive(string name) =>
        Loaded.Value.Passives.TryGetValue(name, out var entry) ? entry : null;

    public static IEnumerable<int> Skills(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            int index = Array.FindIndex(SkillNames.Internal, n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) yield return index;
        }
    }

    private static HashSet<int> ToSet(IEnumerable<string> names) => Skills(names).ToHashSet();
}
