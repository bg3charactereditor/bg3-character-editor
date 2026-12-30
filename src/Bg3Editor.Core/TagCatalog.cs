using LSLib.LS;

namespace Bg3Editor.Core;

/// <summary>A character tag the editor knows by name.</summary>
public sealed class CharacterTag
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public required string Description { get; init; }
    public TagGroup Group { get; init; } = TagGroup.Safe;
    public string WikiLink { get; init; } = "";
}

/// <summary>Safe tags change little beyond the dialogue that reads them; story tags can change quests, companions or identity checks.</summary>
public enum TagGroup { Safe, Story }

/// <summary>
/// Character tags the editor can add to or remove from a character's story tag
/// list (the Osiris tag list in the save). Safe tags are listed here; story tags
/// are in TagCatalogData.cs. Each tag ID is the game's Tags file name.
/// </summary>
public static partial class TagCatalog
{
    public static readonly CharacterTag[] Addable =
    {
        new()
        {
            Id = "cd873546-4158-4d9a-9c87-958ea63a1b08",
            Name = "ACT1_DEN_FAITHWARDEN",
            DisplayName = "Faithwarden",
            Description = "Honorary title Kagha gives a druid in Act One. Two Act Two dialogues at Last Light Inn read it. It does not give the Pale Oak staff or the other Act One rewards.",
            WikiLink = "https://bg3.wiki/wiki/Faithwarden"
        },
        new()
        {
            Id = "f09707c1-7c58-4611-a06b-ce34dd2826c6",
            Name = "VOLO_SLAYER",
            DisplayName = "Slayer's Death Growl",
            Description = "Dark Urge only: while in Slayer form the character also gets the Death Growl aura the game normally gives after an Act Three event. It does nothing for other characters.",
            WikiLink = "https://bg3.wiki/wiki/Slayer"
        }
    };

    public static IEnumerable<CharacterTag> All => Addable.Concat(Story);

    public static CharacterTag? FindAddable(string text)
    {
        string wanted = (text ?? "").Trim();
        return All.FirstOrDefault(tag =>
            tag.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || tag.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || tag.DisplayName.Equals(wanted, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Finds the tag to add or remove, or explains in plain English why it cannot be changed.</summary>
    public static CharacterTag Resolve(string text)
    {
        var tag = FindAddable(text);
        if (tag != null) return tag;
        throw new SaveFormatException($"\"{text}\" is not a tag this editor can change. Use the tag's name, such as Faithwarden or DARK_JUSTICIAR; the tags command lists them.");
    }

    /// <summary>A readable name for a stored tag ID.</summary>
    public static string Display(string id, IReadOnlyDictionary<string, string>? gameNames = null)
    {
        var known = All.FirstOrDefault(tag => tag.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (known != null) return Readable(known.DisplayName);
        if (gameNames != null && gameNames.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name)) return ReadableGameName(name);
        if (TagGameNames.ById.TryGetValue(id, out var builtIn) && !string.IsNullOrWhiteSpace(builtIn)) return ReadableGameName(builtIn);
        return "Unknown tag " + id;
    }

    /// <summary>The game's own name for a stored tag (such as PLAYABLE), or null when no name is known.</summary>
    public static string? GameName(string id) =>
        TagGameNames.ById.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name) ? name : null;

    /// <summary>
    /// Tidies run-together catalog names into readable ones, using the spellings in the
    /// game's own tag descriptions (for example "High Half-Elf"). Meanings are not changed.
    /// </summary>
    public static string Readable(string displayName)
    {
        string result = displayName;
        foreach (var (from, to) in ReadableNames)
            result = ReplaceWord(result, from, to);
        return result;
    }

    private static readonly (string From, string To)[] ReadableNames =
    {
        ("Folkhero", "Folk Hero"),
        ("Highhalfelf", "High Half-Elf"),
        ("Woodhalfelf", "Wood Half-Elf"),
        ("Drowhalfelf", "Drow Half-Elf"),
        ("Halfelf", "Half-Elf"),
        ("Halforc", "Half-Orc"),
        ("Highelf", "High Elf"),
        ("Woodelf", "Wood Elf"),
        ("Drowelf", "Drow"),
        ("Lolthdrowelf", "Lolth-Sworn Drow"),
        ("Seldarinedrowelf", "Seldarine Drow"),
        ("Deepgnome", "Deep Gnome"),
        ("Forestgnome", "Forest Gnome"),
        ("Rockgnome", "Rock Gnome"),
        ("Duergardwarf", "Duergar"),
        ("Hilldwarf", "Hill Dwarf"),
        ("Mountaindwarf", "Mountain Dwarf"),
        ("Lightfoothalfling", "Lightfoot Halfling"),
        ("Mephistophelestiefling", "Mephistopheles Tiefling"),
        ("Zarieltiefling", "Zariel Tiefling"),
        ("Aggressivebeast", "Aggressive Beast"),
        ("Wildmagic", "Wild Magic"),
        ("Laezel", "Lae'zel"),
        ("Align Evil", "Alignment: Evil"),
        ("Align Good", "Alignment: Good"),
        ("Align Neutral", "Alignment: Neutral"),
        ("Daisy Desiretrack", "Daisy: Desire Track"),
        ("Daisy Feartrack", "Daisy: Fear Track"),
        ("Daisy Reasontrack", "Daisy: Reason Track"),
        ("Daisy Female Voice", "Daisy: Female Voice"),
        ("Daisy Male Voice", "Daisy: Male Voice"),
    };

    private static string ReplaceWord(string text, string from, string to)
    {
        int at = text.IndexOf(from, StringComparison.Ordinal);
        while (at >= 0)
        {
            bool startOk = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
            int end = at + from.Length;
            bool endOk = end == text.Length || !char.IsLetterOrDigit(text[end]);
            if (startOk && endOk)
            {
                text = text[..at] + to + text[end..];
                at = text.IndexOf(from, at + to.Length, StringComparison.Ordinal);
            }
            else at = text.IndexOf(from, at + 1, StringComparison.Ordinal);
        }
        return text;
    }

    /// <summary>Turns a game tag name such as ILLITHID_HIDDEN_CHECK into "Illithid Hidden Check".</summary>
    public static string ReadableGameName(string gameName)
    {
        var words = gameName.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant());
        string text = string.Join(" ", words);
        return text.Length == 0 ? gameName : Readable(text);
    }

    /// <summary>
    /// Finds a tag to remove from a character's saved story tag list. Any tag stored
    /// there can be removed, including tags the game added itself that the editor
    /// cannot add. Accepts the catalog name, the game name, or the stored tag ID.
    /// </summary>
    public static CharacterTag ResolveRemovable(string text, IReadOnlyList<string> storedIds)
    {
        string wanted = (text ?? "").Trim();
        var addable = FindAddable(wanted);
        if (addable != null) return addable;
        foreach (var id in storedIds)
        {
            string? game = GameName(id);
            if (id.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                || (game != null && (game.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                    || ReadableGameName(game).Equals(wanted, StringComparison.OrdinalIgnoreCase))))
                return StoredTag(id);
        }
        throw new SaveFormatException($"\"{text}\" is not a tag this editor can change, and it is not in this character's saved tag list.");
    }

    /// <summary>A tag that is stored on a character, whether or not the editor can add it.</summary>
    public static CharacterTag StoredTag(string id)
    {
        var known = All.FirstOrDefault(tag => tag.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (known != null) return known;
        string? game = GameName(id);
        return new CharacterTag
        {
            Id = id.ToLowerInvariant(),
            Name = game ?? id,
            DisplayName = Display(id),
            Description = "",
            // Only the two safe tags are known not to affect quests.
            Group = TagGroup.Story
        };
    }

    /// <summary>True when removing this stored tag is a story change that needs confirmation.</summary>
    public static bool RemovalNeedsConfirmation(string id) => StoredTag(id).Group == TagGroup.Story;

    /// <summary>Plain warnings for every story tag in an edit; empty when the edit has none.</summary>
    public static List<string> StoryWarnings(IEnumerable<string> tagTexts) =>
        tagTexts.Select(Resolve).Where(tag => tag.Group == TagGroup.Story)
            .DistinctBy(tag => tag.Id, StringComparer.OrdinalIgnoreCase)
            .Select(tag => Readable(tag.DisplayName) + " (" + tag.Name + "): " + tag.Description).ToList();

    /// <summary>
    /// Warnings for a save edit: every story tag added, and every tag removed except the safe tags.
    /// Removed tags may be ones the game added itself, named by ID or game name.
    /// </summary>
    public static List<string> StoryWarnings(IEnumerable<string> added, IEnumerable<string> removed, IReadOnlyList<string> storedIds)
    {
        var warnings = StoryWarnings(added);
        foreach (var text in removed)
        {
            CharacterTag tag;
            try { tag = ResolveRemovable(text, storedIds); }
            catch (SaveFormatException) { continue; }
            if (tag.Group != TagGroup.Story) continue;
            string line = tag.Description.Length > 0
                ? Readable(tag.DisplayName) + " (" + tag.Name + "): " + tag.Description
                : Display(tag.Id) + " (" + tag.Name + "): removing a tag the game gave this character can change dialogue, companions or quests that check it.";
            string prefix = "Remove ";
            if (!warnings.Contains(prefix + line)) warnings.Add(prefix + line);
        }
        return warnings;
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Tag names read from the player's game install (Tags folders in the game
    /// packages, later packages win). Empty when the game folder is missing.
    /// Nothing from the game is stored in the editor.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ReadGameNames(string? gameFolder)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(gameFolder) || !GameInstall.LooksLikeGameFolder(gameFolder)) return map;
        string data = GameInstall.DataFolder(gameFolder);
        lock (Gate)
        {
            if (Cache.TryGetValue(data, out var cached)) return cached;
        }
        var packages = new[] { "Shared.pak", "Gustav.pak", "GustavX.pak" }
            .Select(name => Path.Combine(data, name))
            .Concat(Directory.GetFiles(data, "Patch*.pak").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            .Where(File.Exists);
        foreach (var pak in packages)
        {
            try
            {
                using var package = new PackageReader().Read(pak);
                foreach (var file in package.Files)
                {
                    string name = file.Name.Replace('\\', '/');
                    if (!name.Contains("/Tags/", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".lsf", StringComparison.OrdinalIgnoreCase)) continue;
                    string id = Path.GetFileNameWithoutExtension(name);
                    if (!Guid.TryParse(id, out _)) continue;
                    try
                    {
                        using var stream = file.CreateContentReader();
                        using var memory = new MemoryStream();
                        stream.CopyTo(memory);
                        memory.Position = 0;
                        var resource = new LSFReader(memory).Read();
                        var settings = new NodeSerializationSettings();
                        foreach (var region in resource.Regions.Values)
                        {
                            if (region.Attributes.TryGetValue("Name", out var attribute))
                            {
                                string text = attribute.AsString(settings).Trim();
                                if (text.Length > 0) map[id.ToLowerInvariant()] = text;
                            }
                        }
                    }
                    catch
                    {
                        // An unreadable tag file falls back to the tag ID.
                    }
                }
            }
            catch
            {
                // A package that cannot be opened is skipped.
            }
        }
        lock (Gate) Cache[data] = map;
        return map;
    }
}
