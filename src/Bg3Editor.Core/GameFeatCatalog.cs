using System.Text.Json;
using System.Xml.Linq;
using LSLib.LS;

namespace Bg3Editor.Core;

public sealed class GameFeat
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public required string Description { get; init; }
    public string Selectors { get; init; } = "";
    public string PassivesAdded { get; init; } = "";
    public bool CanTakeMultiple { get; init; }
    public bool CanAdd => string.IsNullOrWhiteSpace(Selectors);
    public bool CanAddBonus => CanAdd && FeatNames.SplitPassives(PassivesAdded).Length > 0;
    public string[] PassiveNames => FeatNames.SplitPassives(PassivesAdded);
}

/// <summary>
/// Reads feats, class names, feat levels, and action-resource names from the
/// player's installed game packages. The files stay in the game folder.
/// </summary>
public sealed partial class GameFeatCatalog
{
    private static readonly object CacheGate = new();
    private static string? _cachedFolder;
    private static string? _cachedStamp;
    private static GameFeatCatalog? _cached;

    private readonly Dictionary<string, GameFeat> _feats = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _featNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<int>> _featLevels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GameActionResource> _resources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _passiveNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the game's Passive stats were read, so a passive ID can be checked against them.</summary>
    public bool HasPassiveData => _passiveNames.Count > 0;

    /// <summary>True when the installed game's Passive stats contain this passive ID.</summary>
    public bool HasPassive(string id) => !string.IsNullOrWhiteSpace(id) && _passiveNames.ContainsKey(id.Trim());

    /// <summary>The passive's English in-game name from the installed game, or null.</summary>
    public string? PassiveName(string id) =>
        !string.IsNullOrWhiteSpace(id) && _passiveNames.TryGetValue(id.Trim(), out var name) && name.Length > 0 ? name : null;

    public IReadOnlyList<GameFeat> Feats => _feats.Values.OrderBy(f => f.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();

    public static GameFeatCatalog Read(string gameFolder)
    {
        if (!GameInstall.LooksLikeGameFolder(gameFolder))
            throw new SaveFormatException("That folder does not look like a Baldur's Gate 3 install.");

        string full = Path.GetFullPath(gameFolder);
        string stamp = CacheStamp(full);
        lock (CacheGate)
        {
            if (_cached != null && _cachedFolder == full && _cachedStamp == stamp)
                return _cached;
        }

        var disk = ReadDiskCache(full, stamp);
        if (disk != null)
        {
            lock (CacheGate)
            {
                _cachedFolder = full;
                _cachedStamp = stamp;
                _cached = disk;
            }
            return disk;
        }

        var catalog = ReadUncached(full);
        WriteDiskCache(full, stamp, catalog);
        lock (CacheGate)
        {
            _cachedFolder = full;
            _cachedStamp = stamp;
            _cached = catalog;
        }
        return catalog;
    }

    internal static void ForgetMemoryCache()
    {
        lock (CacheGate)
        {
            _cachedFolder = null;
            _cachedStamp = null;
            _cached = null;
            ActionResourceCatalog.ForgetMemoryCache();
        }
    }

    public GameFeat? Find(string nameOrId)
    {
        if (string.IsNullOrWhiteSpace(nameOrId)) return null;
        string key = nameOrId.Trim();
        if (_feats.TryGetValue(key, out var byId)) return byId;
        if (_featNames.TryGetValue(key, out var id) && _feats.TryGetValue(id, out var byName)) return byName;
        string compact = Compact(key);
        foreach (var feat in _feats.Values)
        {
            if (Compact(feat.Name) == compact || Compact(feat.DisplayName) == compact)
                return feat;
        }
        return null;
    }

    public string? ClassName(string classId) =>
        _classes.TryGetValue(classId, out var name) ? name : null;

    public bool TryFeatLevels(string classId, out HashSet<int> levels) =>
        _featLevels.TryGetValue(classId, out levels!);

    public static GameFeatCatalog ReadActionResources(string gameFolder)
    {
        var catalog = new GameFeatCatalog();
        AttachResources(gameFolder, catalog);
        return catalog;
    }

    public GameActionResource? Resource(string resourceId) =>
        _resources.TryGetValue(resourceId, out var resource) ? resource : null;

    public string? ResourceName(string resourceId)
    {
        var resource = Resource(resourceId);
        if (resource == null) return null;
        if (!string.IsNullOrWhiteSpace(resource.DisplayName) && !FeatNames.LooksLikeGuid(resource.DisplayName))
            return resource.DisplayName;
        if (!string.IsNullOrWhiteSpace(resource.Name) && !FeatNames.LooksLikeGuid(resource.Name))
            return ActionResourceNames.Spaced(resource.Name);
        return null;
    }

    private static GameFeatCatalog ReadUncached(string gameFolder)
    {
        string data = GameInstall.DataFolder(gameFolder);
        var loca = ReadLocalization(data);
        var catalog = new GameFeatCatalog();
        var progressionTables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pak in PackageOrder(data))
        {
            try { ReadPackage(pak, catalog, loca, progressionTables, classesOnly: true); }
            catch { /* a package that cannot be read is skipped */ }
        }
        foreach (var pak in PackageOrder(data))
        {
            try { ReadPackage(pak, catalog, loca, progressionTables, classesOnly: false); }
            catch { /* a package that cannot be read is skipped */ }
        }

        if (catalog._feats.Count == 0)
            throw new SaveFormatException("No feats were found in that game folder.");
        AttachResources(gameFolder, catalog);
        return catalog;
    }

    private static void AttachResources(string gameFolder, GameFeatCatalog catalog)
    {
        try
        {
            foreach (var resource in ActionResourceCatalog.Read(gameFolder).Values)
                catalog._resources[resource.Id] = resource;
        }
        catch
        {
            // Feat names can still be shown if the action-resource list cannot be read.
        }
    }

    private static void ReadPackage(string pakPath, GameFeatCatalog catalog, Dictionary<string, string> loca, Dictionary<string, string> progressionTables, bool classesOnly)
    {
        using var package = new PackageReader().Read(pakPath);
        foreach (var file in package.Files)
        {
            string name = file.Name.Replace('\\', '/');
            bool featFile = name.Contains("/Feats/", StringComparison.OrdinalIgnoreCase) && (name.EndsWith(".lsx", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".lsf", StringComparison.OrdinalIgnoreCase));
            bool classFile = name.Contains("ClassDescription", StringComparison.OrdinalIgnoreCase) && (name.EndsWith(".lsx", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".lsf", StringComparison.OrdinalIgnoreCase));
            bool progressionFile = name.Contains("/Progressions/", StringComparison.OrdinalIgnoreCase) && (name.EndsWith(".lsx", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".lsf", StringComparison.OrdinalIgnoreCase));
            bool passiveFile = name.EndsWith("/Stats/Generated/Data/Passive.txt", StringComparison.OrdinalIgnoreCase);
            if (classesOnly && !classFile) continue;
            if (!classesOnly && classFile) continue;
            if (!featFile && !classFile && !progressionFile && !passiveFile) continue;

            byte[] bytes;
            try { bytes = ReadFile(file); }
            catch { continue; }

            if (passiveFile)
            {
                foreach (var pair in ReadPassiveNames(DecodeText(bytes), loca))
                    if (pair.Value.Length > 0 || !catalog._passiveNames.ContainsKey(pair.Key))
                        catalog._passiveNames[pair.Key] = pair.Value;
            }
            else if (featFile) ReadFeats(bytes, name, catalog, loca);
            else if (classFile) ReadClasses(bytes, name, catalog, progressionTables);
            else ReadProgressions(bytes, name, catalog, progressionTables);
        }
    }

    private static void ReadFeats(byte[] bytes, string name, GameFeatCatalog catalog, Dictionary<string, string> loca)
    {
        foreach (var node in Nodes(bytes, name, "Feat"))
        {
            string id = node.Value("UUID");
            string featName = node.Value("Name");
            if (!LooksLikeGuid(id) || string.IsNullOrWhiteSpace(featName)) continue;
            string display = Localized(node.Value("DisplayName"), node.Handle("DisplayName"), loca, FeatNames.Spaced(featName));
            string description = Localized(node.Value("Description"), node.Handle("Description"), loca, "");
            var feat = new GameFeat
            {
                Id = id.ToLowerInvariant(),
                Name = featName,
                DisplayName = display,
                Description = ShortDescription(description),
                Selectors = node.Value("Selectors"),
                PassivesAdded = node.Value("PassivesAdded"),
                CanTakeMultiple = node.Value("CanBeTakenMultipleTimes") is "true" or "True" or "1"
            };
            catalog._feats[feat.Id] = feat;
            catalog._featNames[feat.Name] = feat.Id;
            catalog._featNames[feat.DisplayName] = feat.Id;
        }
    }

    /// <summary>
    /// Passive IDs and English names from a stats Passive.txt: "new entry", "using" (inherits the
    /// parent's name) and data "DisplayName" "handle;version". A passive with no readable name maps to "".
    /// </summary>
    public static Dictionary<string, string> ReadPassiveNames(string text, IReadOnlyDictionary<string, string> loca)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("new entry ", StringComparison.Ordinal))
            {
                current = Quoted(line, 0);
                if (current != null && !names.ContainsKey(current)) names[current] = "";
                continue;
            }
            if (current == null) continue;
            if (line.StartsWith("type ", StringComparison.Ordinal) && Quoted(line, 0) is string type && type != "PassiveData")
            {
                names.Remove(current);
                current = null;
                continue;
            }
            if (line.StartsWith("using ", StringComparison.Ordinal))
            {
                if (Quoted(line, 0) is string parent) parents[current] = parent;
                continue;
            }
            if (line.StartsWith("data ", StringComparison.Ordinal) && Quoted(line, 0) == "DisplayName" && Quoted(line, 1) is string value)
            {
                string handle = value.Split(';')[0].Trim();
                if (loca.TryGetValue(handle, out var display) && !string.IsNullOrWhiteSpace(display))
                    names[current] = System.Text.RegularExpressions.Regex.Replace(display, "<[^>]+>", "").Trim();
            }
        }
        foreach (var id in names.Keys.ToList())
        {
            if (names[id].Length > 0) continue;
            string at = id;
            for (int hops = 0; hops < 8 && parents.TryGetValue(at, out var parent); hops++)
            {
                if (names.TryGetValue(parent, out var inherited) && inherited.Length > 0) { names[id] = inherited; break; }
                at = parent;
            }
        }
        return names;
    }

    private static string? Quoted(string line, int index)
    {
        int at = 0;
        for (int i = 0; ; i++)
        {
            int open = line.IndexOf('"', at);
            if (open < 0) return null;
            int close = line.IndexOf('"', open + 1);
            if (close < 0) return null;
            if (i == index) return line.Substring(open + 1, close - open - 1);
            at = close + 1;
        }
    }

    private static void ReadClasses(byte[] bytes, string name, GameFeatCatalog catalog, Dictionary<string, string> progressionTables)
    {
        foreach (var node in Nodes(bytes, name, "ClassDescription"))
        {
            string id = node.Value("UUID");
            string className = node.Value("Name");
            if (!LooksLikeGuid(id) || string.IsNullOrWhiteSpace(className)) continue;
            catalog._classes[id.ToLowerInvariant()] = className;
            string table = node.Value("ProgressionTableUUID");
            if (LooksLikeGuid(table))
                progressionTables[table.ToLowerInvariant()] = id.ToLowerInvariant();
        }
    }

    private static void ReadProgressions(byte[] bytes, string name, GameFeatCatalog catalog, Dictionary<string, string> progressionTables)
    {
        foreach (var node in Nodes(bytes, name, "Progression"))
        {
            if (!int.TryParse(node.Value("Level"), out int level) || level < 1) continue;
            string table = node.Value("TableUUID");
            if (!LooksLikeGuid(table) || !progressionTables.TryGetValue(table.ToLowerInvariant(), out var classId))
                continue;
            string text = string.Join(";", node.Values);
            if (text.Contains("SelectFeat", StringComparison.OrdinalIgnoreCase) || text.Contains("Feat", StringComparison.OrdinalIgnoreCase) && text.Contains("Select", StringComparison.OrdinalIgnoreCase))
            {
                if (!catalog._featLevels.TryGetValue(classId, out var levels))
                {
                    levels = new HashSet<int>();
                    catalog._featLevels[classId] = levels;
                }
                levels.Add(level);
            }
        }
    }

    private static IEnumerable<DataNode> Nodes(byte[] bytes, string name, string nodeName)
    {
        if (name.EndsWith(".lsx", StringComparison.OrdinalIgnoreCase) || LooksLikeXml(bytes))
            return XmlNodes(bytes, nodeName);
        return LsfNodes(bytes, nodeName);
    }

    private static bool LooksLikeXml(byte[] bytes)
    {
        int i = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) i = 3;
        while (i < bytes.Length && bytes[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        return i < bytes.Length && bytes[i] == (byte)'<';
    }

    private static List<DataNode> XmlNodes(byte[] bytes, string nodeName)
    {
        var result = new List<DataNode>();
        try
        {
            var doc = XDocument.Parse(DecodeText(bytes));
            foreach (var node in doc.Descendants("node"))
            {
                if (!string.Equals((string?)node.Attribute("id"), nodeName, StringComparison.OrdinalIgnoreCase)) continue;
                var data = new DataNode();
                foreach (var attr in node.Elements("attribute"))
                {
                    string id = (string?)attr.Attribute("id") ?? "";
                    string value = (string?)attr.Attribute("value") ?? "";
                    string handle = (string?)attr.Attribute("handle") ?? "";
                    if (id.Length == 0) continue;
                    data.Fields[id] = value;
                    if (handle.Length > 0) data.Handles[id] = handle;
                    data.Values.Add(value);
                }
                result.Add(data);
            }
        }
        catch
        {
            // A feat file that is not readable XML is skipped.
        }
        return result;
    }

    private static List<DataNode> LsfNodes(byte[] bytes, string nodeName)
    {
        var result = new List<DataNode>();
        try
        {
            using var stream = new MemoryStream(bytes);
            using var reader = new LSFReader(stream);
            var resource = reader.Read();
            var settings = new NodeSerializationSettings();
            foreach (var region in resource.Regions.Values)
                CollectLsf(region, nodeName, settings, result);
        }
        catch
        {
            // A feat file that is not readable LSF is skipped.
        }
        return result;
    }

    private static void CollectLsf(Node node, string nodeName, NodeSerializationSettings settings, List<DataNode> result)
    {
        if (node.Name == nodeName)
        {
            var data = new DataNode();
            foreach (var pair in node.Attributes)
            {
                string value = "";
                try
                {
                    value = pair.Value.Type == AttributeType.UUID
                        ? pair.Value.AsGuid(false).ToString()
                        : pair.Value.AsString(settings).Trim();
                }
                catch { value = ""; }
                data.Fields[pair.Key] = value;
                data.Values.Add(value);
                if (pair.Value.Value is TranslatedString translated && !string.IsNullOrWhiteSpace(translated.Handle))
                    data.Handles[pair.Key] = translated.Handle;
            }
            result.Add(data);
        }
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                CollectLsf(child, nodeName, settings, result);
        }
    }

    private static string Localized(string value, string handle, Dictionary<string, string> loca, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(handle) && loca.TryGetValue(handle, out var text) && !string.IsNullOrWhiteSpace(text) && !FeatNames.LooksLikeGuid(text))
            return text;
        if (!string.IsNullOrWhiteSpace(value) && !LooksLikeGuid(value) && !value.StartsWith('h'))
            return value;
        string chosen = string.IsNullOrWhiteSpace(fallback) ? value : fallback;
        return FeatNames.LooksLikeGuid(chosen) ? FeatNames.Unknown : chosen;
    }

    private static string ShortDescription(string text)
    {
        string flat = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (flat.Length <= 180) return flat;
        return flat[..177].TrimEnd() + "...";
    }

    private static Dictionary<string, string> ReadLocalization(string data)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string pak = Path.Combine(data, "Localization", "English.pak");
        if (!File.Exists(pak)) return map;
        try
        {
            using var package = new PackageReader().Read(pak);
            // English.pak also holds small gender-variant files such as
            // Localization/English/Gender/Female/english.loca, which can come before the real
            // Localization/English/english.loca and are empty. Use the real file.
            var file = FindEnglishLocalization(package.Files);
            if (file == null) return map;
            using var stream = new MemoryStream(ReadFile(file));
            var resource = LocaUtils.Load(stream, LocaFormat.Loca);
            foreach (var entry in resource.Entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.Key) && !string.IsNullOrWhiteSpace(entry.Text))
                    map[entry.Key] = entry.Text;
            }
        }
        catch
        {
            // Feat names can fall back to the internal name.
        }
        return map;
    }

    private static IEnumerable<string> PackageOrder(string data)
    {
        var preferred = new[] { "Shared.pak", "Gustav.pak", "GustavX.pak" };
        foreach (var name in preferred)
        {
            string path = Path.Combine(data, name);
            if (File.Exists(path)) yield return path;
        }
        if (!Directory.Exists(data)) yield break;
        foreach (var path in Directory.GetFiles(data, "*.pak").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(path);
            if (preferred.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            string lower = name.ToLowerInvariant();
            if (lower.Contains("texture") || lower.Contains("model") || lower.Contains("material") || lower.Contains("sound") || lower.Contains("voice") || lower.StartsWith("assets"))
                continue;
            yield return path;
        }
    }

    private static string CacheStamp(string gameFolder)
    {
        var parts = new List<string> { "feats5" };
        string data = GameInstall.DataFolder(gameFolder);
        foreach (var pak in PackageOrder(data))
        {
            var info = new FileInfo(pak);
            parts.Add(Path.GetFileName(pak) + ":" + info.Length + ":" + info.LastWriteTimeUtc.Ticks);
        }
        return string.Join("|", parts);
    }

    private static string CachePath(string gameFolder, string stamp)
    {
        string root = UserFolders.Get(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
        string folder = Path.Combine(root, "BG3 Character Editor", "feat-cache");
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(gameFolder + "\n" + stamp)));
        return Path.Combine(folder, key + ".json");
    }

    private static GameFeatCatalog? ReadDiskCache(string gameFolder, string stamp)
    {
        try
        {
            string path = CachePath(gameFolder, stamp);
            if (!File.Exists(path)) return null;
            var cached = JsonSerializer.Deserialize<CachedCatalog>(File.ReadAllText(path));
            if (cached == null || cached.Stamp != stamp || cached.Feats == null || cached.Feats.Count == 0) return null;
            var catalog = new GameFeatCatalog();
            foreach (var feat in cached.Feats)
            {
                catalog._feats[feat.Id] = feat;
                catalog._featNames[feat.Name] = feat.Id;
                catalog._featNames[feat.DisplayName] = feat.Id;
            }
            if (cached.Classes != null)
            {
                foreach (var pair in cached.Classes)
                    catalog._classes[pair.Key] = pair.Value;
            }
            if (cached.FeatLevels != null)
            {
                foreach (var pair in cached.FeatLevels)
                    catalog._featLevels[pair.Key] = pair.Value.ToHashSet();
            }
            if (cached.Passives != null)
            {
                foreach (var pair in cached.Passives)
                    catalog._passiveNames[pair.Key] = pair.Value;
            }
            if (cached.ResourceDefinitions != null)
            {
                foreach (var resource in cached.ResourceDefinitions)
                {
                    if (!string.IsNullOrWhiteSpace(resource.Id))
                        catalog._resources[resource.Id] = resource;
                }
            }
            else if (cached.Resources != null)
            {
                foreach (var pair in cached.Resources)
                {
                    catalog._resources[pair.Key] = new GameActionResource
                    {
                        Id = pair.Key,
                        Name = pair.Value,
                        DisplayName = pair.Value
                    };
                }
            }
            AttachResources(gameFolder, catalog);
            return catalog;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteDiskCache(string gameFolder, string stamp, GameFeatCatalog catalog)
    {
        try
        {
            string path = CachePath(gameFolder, stamp);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            var cached = new CachedCatalog
            {
                Stamp = stamp,
                Feats = catalog._feats.Values.ToList(),
                Classes = catalog._classes,
                FeatLevels = catalog._featLevels.ToDictionary(p => p.Key, p => p.Value.ToList()),
                ResourceDefinitions = catalog._resources.Values.ToList(),
                Passives = catalog._passiveNames
            };
            File.WriteAllText(temp, JsonSerializer.Serialize(cached));
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            // The next read can open the game files again.
        }
    }

    private static byte[] ReadFile(PackagedFileInfo file)
    {
        using var stream = file.CreateContentReader();
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    private static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return System.Text.Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    private static bool LooksLikeGuid(string value) => Guid.TryParse(value, out _);

    private static string Compact(string value) =>
        new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private sealed class DataNode
    {
        public Dictionary<string, string> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Handles { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Values { get; } = new();
        public string Value(string name) => Fields.TryGetValue(name, out var value) ? value : "";
        public string Handle(string name) => Handles.TryGetValue(name, out var value) ? value : "";
    }

    private sealed class CachedCatalog
    {
        public string Stamp { get; set; } = "";
        public List<GameFeat> Feats { get; set; } = new();
        public Dictionary<string, string>? Classes { get; set; }
        public Dictionary<string, List<int>>? FeatLevels { get; set; }
        public Dictionary<string, string>? Resources { get; set; }
        public List<GameActionResource>? ResourceDefinitions { get; set; }
        public Dictionary<string, string>? Passives { get; set; }
    }

    /// <summary>The main English text file in English.pak, not one of the gender-variant files with the same ending.</summary>
    internal static PackagedFileInfo? FindEnglishLocalization(IEnumerable<PackagedFileInfo> files)
    {
        var candidates = files.Where(f => f.Name.Replace('\\', '/').EndsWith("english.loca", StringComparison.OrdinalIgnoreCase)).ToList();
        var main = candidates.FirstOrDefault(f => f.Name.Replace('\\', '/').Equals("Localization/English/english.loca", StringComparison.OrdinalIgnoreCase));
        if (main != null) return main;
        // Older or unusual layouts: the main file is the one directly under Localization/<language>/.
        return candidates.FirstOrDefault(f => f.Name.Replace('\\', '/').Count(c => c == '/') == 2) ?? candidates.FirstOrDefault();
    }
}
