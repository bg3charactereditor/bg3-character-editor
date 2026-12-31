using System.Text.Json;
using System.Xml.Linq;
using LSLib.LS;

namespace Bg3Editor.Core;

/// <summary>
/// Reads action-resource names from the player's installed game packages and
/// English localization. The definitions stay in the game folder. Names already
/// read are kept with the item cache.
/// </summary>
public static class ActionResourceCatalog
{
    private static readonly object CacheGate = new();
    private static string? _cachedFolder;
    private static string? _cachedStamp;
    private static Dictionary<string, GameActionResource>? _cached;
    internal static int UncachedReads { get; private set; }

    public static IReadOnlyDictionary<string, GameActionResource> Read(string gameFolder)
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
            Remember(full, stamp, disk);
            return disk;
        }

        var resources = ReadUncached(full);
        UncachedReads++;
        WriteDiskCache(full, stamp, resources);
        Remember(full, stamp, resources);
        return resources;
    }

    public static GameActionResource? Find(string? resourceId)
    {
        if (string.IsNullOrWhiteSpace(resourceId)) return null;
        lock (CacheGate)
        {
            if (_cached != null && _cached.TryGetValue(resourceId, out var resource))
                return resource;
        }
        return null;
    }

    internal static void Remember(string gameFolder, string stamp, IReadOnlyDictionary<string, GameActionResource> resources)
    {
        lock (CacheGate)
        {
            _cachedFolder = Path.GetFullPath(gameFolder);
            _cachedStamp = stamp;
            _cached = new Dictionary<string, GameActionResource>(resources, StringComparer.OrdinalIgnoreCase);
        }
    }

    internal static void Remember(IEnumerable<GameActionResource> resources)
    {
        var map = new Dictionary<string, GameActionResource>(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in resources)
        {
            if (!string.IsNullOrWhiteSpace(resource.Id))
                map[resource.Id] = resource;
        }
        lock (CacheGate)
        {
            _cached = map;
        }
    }

    internal static List<GameActionResource> Snapshot()
    {
        lock (CacheGate)
        {
            return _cached?.Values.ToList() ?? new List<GameActionResource>();
        }
    }

    internal static void ForgetMemoryCache()
    {
        lock (CacheGate)
        {
            _cachedFolder = null;
            _cachedStamp = null;
            _cached = null;
        }
    }

    internal static string CacheStamp(string gameFolder)
    {
        var parts = new List<string> { "resources2" };
        string data = GameInstall.DataFolder(gameFolder);
        foreach (var pak in PackageOrder(data))
        {
            var info = new FileInfo(pak);
            parts.Add(Path.GetFileName(pak) + ":" + info.Length + ":" + info.LastWriteTimeUtc.Ticks);
        }
        string english = Path.Combine(data, "Localization", "English.pak");
        if (File.Exists(english))
        {
            var info = new FileInfo(english);
            parts.Add("English.pak:" + info.Length + ":" + info.LastWriteTimeUtc.Ticks);
        }
        return string.Join("|", parts);
    }

    private static Dictionary<string, GameActionResource> ReadUncached(string gameFolder)
    {
        string data = GameInstall.DataFolder(gameFolder);
        var loca = ReadLocalization(data);
        var resources = new Dictionary<string, GameActionResource>(StringComparer.OrdinalIgnoreCase);

        foreach (var pak in PackageOrder(data))
        {
            try { ReadPackage(pak, resources, loca); }
            catch { /* a package that cannot be read is skipped */ }
        }

        return resources;
    }

    private static void ReadPackage(string pakPath, Dictionary<string, GameActionResource> resources, Dictionary<string, string> loca)
    {
        using var package = new PackageReader().Read(pakPath);
        foreach (var file in package.Files)
        {
            string name = file.Name.Replace('\\', '/');
            if (!name.Contains("ActionResource", StringComparison.OrdinalIgnoreCase)) continue;
            if (!name.EndsWith(".lsx", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".lsf", StringComparison.OrdinalIgnoreCase))
                continue;

            byte[] bytes;
            try { bytes = ReadFile(file); }
            catch { continue; }
            ReadResources(bytes, name, resources, loca);
        }
    }

    private static void ReadResources(byte[] bytes, string name, Dictionary<string, GameActionResource> resources, Dictionary<string, string> loca)
    {
        foreach (var node in Nodes(bytes, name))
        {
            string id = node.Value("UUID");
            string resourceName = node.Value("Name");
            if (!LooksLikeGuid(id) || string.IsNullOrWhiteSpace(resourceName) || FeatNames.LooksLikeGuid(resourceName))
                continue;

            string display = Localized(node.Value("DisplayName"), node.Handle("DisplayName"), loca, ActionResourceNames.Spaced(resourceName));
            if (FeatNames.LooksLikeGuid(display) || string.IsNullOrWhiteSpace(display) || display == "%%% EMPTY")
                display = ActionResourceNames.Spaced(resourceName);

            resources[id.ToLowerInvariant()] = new GameActionResource
            {
                Id = id.ToLowerInvariant(),
                Name = resourceName,
                DisplayName = display,
                ReplenishType = node.Value("ReplenishType"),
                Hidden = IsTrue(node.Value("IsHidden")),
                ShowOnActionResourcePanel = node.Value("ShowOnActionResourcePanel") is not ("False" or "false" or "0")
            };
        }
    }

    private static IEnumerable<DataNode> Nodes(byte[] bytes, string name)
    {
        if (name.EndsWith(".lsx", StringComparison.OrdinalIgnoreCase) || LooksLikeXml(bytes))
            return XmlNodes(bytes);
        return LsfNodes(bytes);
    }

    private static bool LooksLikeXml(byte[] bytes)
    {
        int i = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) i = 3;
        while (i < bytes.Length && bytes[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        return i < bytes.Length && bytes[i] == (byte)'<';
    }

    private static List<DataNode> XmlNodes(byte[] bytes)
    {
        var result = new List<DataNode>();
        try
        {
            var doc = XDocument.Parse(DecodeText(bytes));
            foreach (var node in doc.Descendants("node"))
            {
                if (!string.Equals((string?)node.Attribute("id"), "ActionResourceDefinition", StringComparison.OrdinalIgnoreCase))
                    continue;
                var data = new DataNode();
                foreach (var attr in node.Elements("attribute"))
                {
                    string id = (string?)attr.Attribute("id") ?? "";
                    string value = (string?)attr.Attribute("value") ?? "";
                    string handle = (string?)attr.Attribute("handle") ?? "";
                    if (id.Length == 0) continue;
                    data.Fields[id] = value;
                    if (handle.Length > 0) data.Handles[id] = handle;
                }
                result.Add(data);
            }
        }
        catch
        {
            // A resource file that is not readable XML is skipped.
        }
        return result;
    }

    private static List<DataNode> LsfNodes(byte[] bytes)
    {
        var result = new List<DataNode>();
        try
        {
            using var stream = new MemoryStream(bytes);
            using var reader = new LSFReader(stream);
            var resource = reader.Read();
            var settings = new NodeSerializationSettings();
            foreach (var region in resource.Regions.Values)
                CollectLsf(region, settings, result);
        }
        catch
        {
            // A resource file that is not readable LSF is skipped.
        }
        return result;
    }

    private static void CollectLsf(Node node, NodeSerializationSettings settings, List<DataNode> result)
    {
        if (node.Name == "ActionResourceDefinition")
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
                if (pair.Value.Value is TranslatedString translated && !string.IsNullOrWhiteSpace(translated.Handle))
                    data.Handles[pair.Key] = translated.Handle;
            }
            result.Add(data);
        }
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                CollectLsf(child, settings, result);
        }
    }

    private static string Localized(string value, string handle, Dictionary<string, string> loca, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(handle) && loca.TryGetValue(handle, out var text) && IsReadable(text))
            return text;
        if (IsReadable(value) && !value.StartsWith('h') && value != "%%% EMPTY")
            return value;
        return fallback;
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
            // Resource names can fall back to the spaced internal name.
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

    private static string CachePath(string gameFolder, string stamp)
    {
        string root = UserFolders.Get(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
        string folder = Path.Combine(root, "BG3 Character Editor", "item-cache");
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(gameFolder + "\n" + stamp + "\nresources")));
        return Path.Combine(folder, key + ".json");
    }

    private static Dictionary<string, GameActionResource>? ReadDiskCache(string gameFolder, string stamp)
    {
        try
        {
            string path = CachePath(gameFolder, stamp);
            if (!File.Exists(path)) return null;
            var cached = JsonSerializer.Deserialize<CachedResources>(File.ReadAllText(path));
            if (cached == null || cached.Stamp != stamp || cached.Resources == null || cached.Resources.Count == 0)
                return null;
            var map = new Dictionary<string, GameActionResource>(StringComparer.OrdinalIgnoreCase);
            foreach (var resource in cached.Resources)
            {
                if (!string.IsNullOrWhiteSpace(resource.Id))
                    map[resource.Id] = resource;
            }
            return map.Count == 0 ? null : map;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteDiskCache(string gameFolder, string stamp, Dictionary<string, GameActionResource> resources)
    {
        if (resources.Count == 0) return;
        try
        {
            string path = CachePath(gameFolder, stamp);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new CachedResources
            {
                Stamp = stamp,
                Resources = resources.Values.ToList()
            }));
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

    private static bool IsTrue(string value) => value is "True" or "true" or "1";

    private static bool IsReadable(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !FeatNames.LooksLikeGuid(value);

    private sealed class DataNode
    {
        public Dictionary<string, string> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Handles { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string Value(string name) => Fields.TryGetValue(name, out var value) ? value : "";
        public string Handle(string name) => Handles.TryGetValue(name, out var value) ? value : "";
    }

    private sealed class CachedResources
    {
        public string Stamp { get; set; } = "";
        public List<GameActionResource> Resources { get; set; } = new();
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
