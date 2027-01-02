namespace Bg3Editor.Core;

/// <summary>One base-game background: its id, in-game name, story tag and the two skills it gives.</summary>
public sealed class BackgroundInfo
{
    public required string Id { get; init; }
    /// <summary>Internal name, for example "FolkHero".</summary>
    public required string Name { get; init; }
    /// <summary>The name the game shows, for example "Folk Hero".</summary>
    public required string DisplayName { get; init; }
    /// <summary>The story tag the game gives a character with this background (what Inspiration goals and dialogue check).</summary>
    public required string TagId { get; init; }
    /// <summary>The tag's game name, for example "FOLKHERO".</summary>
    public required string TagName { get; init; }
    /// <summary>The two skill proficiencies, in-game names.</summary>
    public required string[] Skills { get; init; }
    /// <summary>The Haunted One: the game gives it only to the Dark Urge.</summary>
    public bool DarkUrgeOnly { get; init; }

    public string SkillText => string.Join(" and ", Skills);
    public override string ToString() => DisplayName;
}

/// <summary>Whether a character's background may be changed, and what to tell the user.</summary>
public enum BackgroundRole
{
    /// <summary>A custom character (Tav) or a hireling: changeable.</summary>
    Custom,
    /// <summary>An origin character (Shadowheart, Gale ...): changeable with a warning about their own scenes.</summary>
    Origin,
    /// <summary>The Dark Urge or any Haunted One: blocked.</summary>
    DarkUrge,
    /// <summary>The background could not be read or is not a base-game background: blocked.</summary>
    Unknown
}

/// <summary>
/// Base-game backgrounds. Evidence for how a save stores them (see docs/BACKGROUND-CHANGE.md):
/// - game.character_creation.v0.BackgroundComponent: one 16-byte background id per character. It is the
///   only place a character's background id is stored.
/// - The background's skills, passive and tag are not stored on a custom character; the game rebuilds them
///   from this id when the save loads. Origin characters also carry their background tag in their story
///   tag list (game.tags.v0.OsirisComponent).
/// - Inspiration goal tracking for party members is in the story (StorySave.bin):
///   DB_GLO_Backgrounds_Players(character, tag) and DB_GLO_Backgrounds_Tags(tag).
/// - Completed goals are kept per background for the whole game (game.background.v0.GoalsComponent) and
///   are not tied to a character's current background, so they are left as they are.
/// Ids and tags were read from test saves where present (Acolyte, Charlatan, Entertainer, Folk Hero,
/// Guild Artisan, Haunted One, Noble, Outlander, Sage, Soldier); Criminal and Urchin ids come from public
/// data and are checked against the game files when the game is installed.
/// </summary>
public static class BackgroundCatalog
{
    public const string DarkUrgeOrigin = "5af0f42c-9b32-4c3c-b108-46c44196081b";
    public const string HauntedOneId = "20d865ea-03bd-47bf-97d3-777e1b36b073";

    /// <summary>Origin ids seen in the saves for the six origin companions.</summary>
    public static readonly IReadOnlyDictionary<string, string> CompanionOrigins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["efc9d114-0296-4a30-b701-365fc07d44fb"] = "Wyll",
        ["2bb39cf2-4649-4238-8d0c-44f62b5a3dfd"] = "Shadowheart",
        ["35c3caad-5543-4593-be75-e7deba30f062"] = "Gale",
        ["fb3bc4c3-49eb-4944-b714-d0cb357bb635"] = "Lae'zel",
        ["b8b4a974-b045-45f6-9516-b457b8773abd"] = "Karlach",
        ["3780c689-d903-41c2-bf64-1e6ec6a8e1e5"] = "Astarion",
    };

    private static readonly string[] OriginNames = { "Wyll", "Shadowheart", "Gale", "Lae'zel", "Karlach", "Astarion", "Halsin", "Minthara", "Jaheira", "Minsc" };

    public static readonly IReadOnlyList<BackgroundInfo> BuiltIn = new List<BackgroundInfo>
    {
        new() { Id = "633aa4be-365f-4358-ba56-e2b85f9a88ec", Name = "Acolyte", DisplayName = "Acolyte", TagId = "906d1961-e9c6-4170-b775-62797a0efe1c", TagName = "ACOLYTE", Skills = new[] { "Insight", "Religion" } },
        new() { Id = "76925f0b-3ec8-4f42-86a9-cd4f745af2ac", Name = "Charlatan", DisplayName = "Charlatan", TagId = "07925e5b-af3d-4743-a565-b9fee04c24ac", TagName = "CHARLATAN", Skills = new[] { "Deception", "Sleight of Hand" } },
        new() { Id = "e8c84134-5e91-4ecc-881a-efc47680129b", Name = "Criminal", DisplayName = "Criminal", TagId = "74ed9de3-fff5-419a-949b-18bd5e17944e", TagName = "CRIMINAL", Skills = new[] { "Deception", "Stealth" } },
        new() { Id = "229775c9-3044-4779-a3bb-532c39238e03", Name = "Entertainer", DisplayName = "Entertainer", TagId = "bd3cfefd-5fe2-47ea-bd3c-e99eaad9b714", TagName = "ENTERTAINER", Skills = new[] { "Acrobatics", "Performance" } },
        new() { Id = "efcb0b57-5d5a-4a54-a7b3-a618829fe379", Name = "FolkHero", DisplayName = "Folk Hero", TagId = "9c38904c-4aed-4d22-9038-fc7d103aaed5", TagName = "FOLKHERO", Skills = new[] { "Animal Handling", "Survival" } },
        new() { Id = "e9aeac40-6c4e-4d81-9a24-e9eeb6208e85", Name = "GuildArtisan", DisplayName = "Guild Artisan", TagId = "baf9fb0e-f535-40a0-bb78-3ec289d84e66", TagName = "GUILD_ARTISAN", Skills = new[] { "Insight", "Persuasion" } },
        new() { Id = "7e820dee-a8fc-43b2-8661-2b404454bade", Name = "Noble", DisplayName = "Noble", TagId = "56825486-9cfc-4ec2-87d1-c8065c41774b", TagName = "NOBLE", Skills = new[] { "History", "Persuasion" } },
        new() { Id = "5b1e726f-52bf-4e93-a798-9f93c067ee7f", Name = "Outlander", DisplayName = "Outlander", TagId = "d81df6f9-9f6e-4146-841a-9f285e6ee879", TagName = "OUTLANDER", Skills = new[] { "Athletics", "Survival" } },
        new() { Id = "8807a6c6-d8cf-494b-aec2-cc01d7517a56", Name = "Sage", DisplayName = "Sage", TagId = "dad18490-c61d-4958-805c-f017eb68f8a0", TagName = "SAGE", Skills = new[] { "Arcana", "History" } },
        new() { Id = "1252a86e-9baa-4ccb-b8ce-2378ae006f0b", Name = "Soldier", DisplayName = "Soldier", TagId = "d135f265-c2e1-4077-a836-b548ee871681", TagName = "SOLDIER", Skills = new[] { "Athletics", "Intimidation" } },
        new() { Id = "ac38525a-222b-4280-9c8e-60d5533b675c", Name = "Urchin", DisplayName = "Urchin", TagId = "2faee476-d77b-42a7-a4c6-2b9ac934673c", TagName = "URCHIN", Skills = new[] { "Sleight of Hand", "Stealth" } },
        new() { Id = HauntedOneId, Name = "HauntedOne", DisplayName = "Haunted One", TagId = "ce00b3b6-238e-4524-851b-3d1f2d2b1189", TagName = "HAUNTED_ONE", Skills = new[] { "Medicine", "Intimidation" }, DarkUrgeOnly = true },
    };

    private static readonly object Gate = new();
    private static string? _cachedFolder;
    private static IReadOnlyList<BackgroundInfo>? _cached;

    /// <summary>
    /// The base-game backgrounds, with names and tags from the installed game when it can be read
    /// (otherwise the built-in list). Cut backgrounds (Hermit, Sailor) and mod backgrounds are not offered.
    /// </summary>
    public static IReadOnlyList<BackgroundInfo> Load(string? gameFolder)
    {
        if (string.IsNullOrWhiteSpace(gameFolder) || !GameInstall.LooksLikeGameFolder(gameFolder)) return BuiltIn;
        string full = Path.GetFullPath(gameFolder);
        lock (Gate)
        {
            if (_cached != null && _cachedFolder == full) return _cached;
        }
        IReadOnlyList<BackgroundInfo> merged;
        try { merged = Merge(GameFeatCatalog.ReadBackgrounds(full)); }
        catch { merged = BuiltIn; }
        lock (Gate)
        {
            _cachedFolder = full;
            _cached = merged;
        }
        return merged;
    }

    /// <summary>Game data overrides the in-game name, and the tag when the game lists exactly one tag.</summary>
    internal static IReadOnlyList<BackgroundInfo> Merge(IReadOnlyList<GameBackground> game)
    {
        var byId = game.GroupBy(g => g.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        var list = new List<BackgroundInfo>();
        foreach (var b in BuiltIn)
        {
            if (!byId.TryGetValue(b.Id, out var g)) { list.Add(b); continue; }
            string name = !string.IsNullOrWhiteSpace(g.DisplayName) && !FeatNames.LooksLikeGuid(g.DisplayName) ? g.DisplayName : b.DisplayName;
            string tag = g.Tags.Count == 1 && Guid.TryParse(g.Tags[0], out _) ? g.Tags[0].ToLowerInvariant() : b.TagId;
            list.Add(new BackgroundInfo { Id = b.Id, Name = b.Name, DisplayName = name, TagId = tag, TagName = b.TagName, Skills = b.Skills, DarkUrgeOnly = b.DarkUrgeOnly });
        }
        return list;
    }

    public static BackgroundInfo? Find(string? idOrName, IReadOnlyList<BackgroundInfo>? list = null)
    {
        if (string.IsNullOrWhiteSpace(idOrName)) return null;
        string wanted = idOrName.Trim();
        string squashed = Squash(wanted);
        foreach (var b in list ?? BuiltIn)
        {
            if (b.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return b;
            if (Squash(b.DisplayName) == squashed || Squash(b.Name) == squashed) return b;
        }
        return null;
    }

    public static string NameOf(string? id, IReadOnlyList<BackgroundInfo>? list = null) =>
        Find(id, list)?.DisplayName ?? (string.IsNullOrWhiteSpace(id) ? "Unknown" : "Unknown background");

    public static bool IsBackgroundTag(string tagId) =>
        BuiltIn.Any(b => b.TagId.Equals(tagId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Decides whether a character's background may be changed.</summary>
    public static BackgroundRole RoleOf(string? backgroundId, string? originId, string displayName, IReadOnlyList<string> storyTags)
    {
        if (string.IsNullOrWhiteSpace(backgroundId) || Find(backgroundId) == null) return BackgroundRole.Unknown;
        if (backgroundId.Equals(HauntedOneId, StringComparison.OrdinalIgnoreCase)) return BackgroundRole.DarkUrge;
        if (originId != null && originId.Equals(DarkUrgeOrigin, StringComparison.OrdinalIgnoreCase)) return BackgroundRole.DarkUrge;
        // REALLY_DARK_URGE
        if (storyTags.Contains("cd611d7d-b67d-42b4-a75c-a0c6091ef8a2", StringComparer.OrdinalIgnoreCase)) return BackgroundRole.DarkUrge;
        if (originId != null && CompanionOrigins.ContainsKey(originId)) return BackgroundRole.Origin;
        if (OriginNames.Contains(displayName, StringComparer.OrdinalIgnoreCase)) return BackgroundRole.Origin;
        return BackgroundRole.Custom;
    }

    /// <summary>Why the background cannot be changed, or null when it can.</summary>
    public static string? BlockReason(BackgroundRole role, string displayName) => role switch
    {
        BackgroundRole.DarkUrge => $"{displayName} is the Dark Urge (Haunted One). The game ties that background to the Dark Urge's own story and Inspiration goals, so it cannot be changed here.",
        BackgroundRole.Unknown => $"{displayName}'s background could not be read, or it is not a base-game background, so it cannot be changed here.",
        _ => null
    };

    /// <summary>Plain-English warnings shown before a background change is saved.</summary>
    public static List<string> Warnings(string displayName, BackgroundRole role, BackgroundInfo from, BackgroundInfo to)
    {
        var list = new List<string>
        {
            $"{displayName}: {from.DisplayName} becomes {to.DisplayName}. Skills from the background change from {from.SkillText} to {to.SkillText}; the game works these out from the background when the save loads.",
            $"Inspiration goals follow the new background: {to.DisplayName} goals can give Inspiration and {from.DisplayName} goals stop counting for {displayName}. Goals already completed stay in the journal under the background they were completed for.",
            $"Dialogue choices that check a background ({from.DisplayName} or {to.DisplayName}) will treat {displayName} as {to.DisplayName} from now on.",
            "If a class skill you picked is also one of the new background's skills, the game does not give a replacement pick. Expertise picked in an old background skill may no longer apply. Withers' respec lets you choose class skills again.",
        };
        if (role == BackgroundRole.Origin)
            list.Add($"{displayName} is an origin character. The game never lets you change an origin's background, so {displayName}'s own scenes may still talk about their original life; any check in those scenes that looks for the {from.DisplayName} background will now fail.");
        return list;
    }

    private static string Squash(string text) => new string(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}

/// <summary>A background as the game files list it.</summary>
public sealed class GameBackground
{
    public required string Id { get; init; }
    public string DisplayName { get; init; } = "";
    public string Passives { get; init; } = "";
    public List<string> Tags { get; init; } = new();
}
