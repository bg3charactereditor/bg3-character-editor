using System.Text.Json;
using LSLib.LS;

namespace Bg3Editor.Core;

public sealed class GameTemplate
{
    public required string Template { get; init; }
    public required string Stats { get; init; }
    public required string DisplayName { get; init; }
    public required string Rarity { get; init; }
    public required bool Stackable { get; init; }
    public required bool StoryItem { get; init; }
    public string Slot { get; init; } = "";
    public string StatsType { get; init; } = "";
    public string Icon { get; init; } = "";
    public string ProficiencyGroup { get; init; } = "";
    public string ItemUseType { get; init; } = "";
    public string ObjectCategory { get; init; } = "";
    public string ItemGroup { get; init; } = "";
    public string Shield { get; init; } = "";
    public string ArmorType { get; init; } = "";
    public bool InventoryType { get; init; }
    public bool ContainerAutoAddOnPickup { get; init; }
}

/// <summary>
/// Reads item templates, stats, and English names from the player's installed
/// game packages through LSLib. The files stay in the game folder.
/// </summary>
public static class GameItemCatalog
{
    private static readonly object CacheGate = new();
    private static string? _cachedFolder;
    private static string? _cachedStamp;
    private static List<GameTemplate>? _cachedItems;
    internal static int UncachedReads { get; private set; }

    public static List<GameTemplate> Read(string gameFolder)
    {
        if (!GameInstall.LooksLikeGameFolder(gameFolder))
            throw new SaveFormatException("That folder does not look like a Baldur's Gate 3 install.");

        string full = Path.GetFullPath(gameFolder);
        string stamp = CacheStamp(full);
        lock (CacheGate)
        {
            if (_cachedItems != null && _cachedFolder == full && _cachedStamp == stamp)
            {
                try { ActionResourceCatalog.Read(full); }
                catch { /* item names can still be used if resource names cannot be read */ }
                return new List<GameTemplate>(_cachedItems);
            }
        }

        var disk = ReadDiskCache(full, stamp);
        if (disk != null)
        {
            lock (CacheGate)
            {
                _cachedFolder = full;
                _cachedStamp = stamp;
                _cachedItems = disk;
            }
            return new List<GameTemplate>(disk);
        }

        var items = ReadUncached(gameFolder);
        UncachedReads++;
        try { ActionResourceCatalog.Read(full); }
        catch { /* item names can still be used if resource names cannot be read */ }
        WriteDiskCache(full, stamp, items);
        lock (CacheGate)
        {
            _cachedFolder = full;
            _cachedStamp = stamp;
            _cachedItems = items;
        }
        return new List<GameTemplate>(items);
    }

    internal static void ForgetMemoryCache()
    {
        lock (CacheGate)
        {
            _cachedFolder = null;
            _cachedStamp = null;
            _cachedItems = null;
            ActionResourceCatalog.ForgetMemoryCache();
        }
    }

    private static List<GameTemplate> ReadUncached(string gameFolder)
    {
        string data = GameInstall.DataFolder(gameFolder);
        var packages = PackageOrder(data).ToList();
        var locaTask = Task.Run(() => ReadLocalization(data));
        var stats = new Dictionary<string, StatsEntry>(StringComparer.OrdinalIgnoreCase);
        var templates = new Dictionary<string, TemplateEntry>(StringComparer.OrdinalIgnoreCase);
        string? lastError = null;
        var parsed = new (Dictionary<string, StatsEntry> Stats, Dictionary<string, TemplateEntry> Templates, string? Error)?[packages.Count];
        Parallel.For(0, packages.Count, i =>
        {
            try
            {
                parsed[i] = ReadPackage(packages[i]);
            }
            catch (Exception ex)
            {
                parsed[i] = (new Dictionary<string, StatsEntry>(StringComparer.OrdinalIgnoreCase),
                    new Dictionary<string, TemplateEntry>(StringComparer.OrdinalIgnoreCase),
                    Path.GetFileName(packages[i]) + ": " + ex.Message);
            }
        });
        foreach (var part in parsed)
        {
            if (part == null) continue;
            if (part.Value.Error != null) lastError = part.Value.Error;
            foreach (var pair in part.Value.Stats)
                stats[pair.Key] = pair.Value;
            foreach (var pair in part.Value.Templates)
                templates[pair.Key] = pair.Value;
        }
        var loca = locaTask.GetAwaiter().GetResult();

        if (templates.Count == 0)
            throw new SaveFormatException("No item templates were found in that game folder."
                + (lastError == null ? "" : " " + lastError));

        var items = new List<GameTemplate>();
        foreach (var template in templates.Values)
        {
            var resolved = ResolveTemplate(template, templates);
            if (!IsItemType(resolved.Type)) continue;
            if (string.IsNullOrWhiteSpace(resolved.Stats) || string.IsNullOrWhiteSpace(resolved.MapKey)) continue;
            if (!resolved.CanPickUp) continue;
            string display = DisplayName(resolved, loca);
            stats.TryGetValue(resolved.Stats, out var entry);
            string slot = entry?.Value("Slot") ?? "";
            if (ItemCatalogFilter.IsExcluded(resolved.MapKey, resolved.Stats, display, slot, resolved.Name)) continue;

            string rarity = entry?.Value("Rarity") ?? "";
            bool stackable = resolved.MaxStack > 1 || (entry != null && ParseInt(entry.Value("MaxStackAmount") ?? "") > 1);
            items.Add(new GameTemplate
            {
                Template = resolved.MapKey,
                Stats = resolved.Stats,
                DisplayName = display,
                Rarity = string.IsNullOrWhiteSpace(rarity) ? "Unknown" : rarity,
                Stackable = stackable,
                StoryItem = resolved.StoryItem,
                Slot = slot,
                StatsType = entry?.Type ?? "",
                Icon = resolved.Icon,
                ProficiencyGroup = entry?.Value("Proficiency Group") ?? "",
                ItemUseType = entry?.Value("ItemUseType") ?? "",
                ObjectCategory = entry?.Value("ObjectCategory") ?? "",
                ItemGroup = entry?.Value("ItemGroup") ?? "",
                Shield = entry?.Value("Shield") ?? "",
                ArmorType = entry?.Value("ArmorType") ?? "",
                InventoryType = resolved.InventoryType,
                ContainerAutoAddOnPickup = resolved.ContainerAutoAddOnPickup
            });
        }

        if (items.Count == 0)
            throw new SaveFormatException("The game folder was found, but no usable item templates could be read.");
        return items;
    }

    public static byte[] ReadPackageFile(string pakPath, string innerName)
    {
        using var package = new PackageReader().Read(pakPath);
        var file = package.Files.FirstOrDefault(f => f.Name.Replace('\\', '/').Equals(innerName.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
            ?? throw new SaveFormatException($"The game package does not contain {innerName}.");
        return ReadFile(file);
    }

    private static string CacheStamp(string gameFolder)
    {
        var parts = new List<string> { "resources4", GameBuild(gameFolder) };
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

    private static string GameBuild(string gameFolder)
    {
        foreach (var name in new[] { "bg3.exe", "bg3_dx11.exe", "bg3_vulkan.exe" })
        {
            string path = Path.Combine(gameFolder, "bin", name);
            if (!File.Exists(path)) continue;
            var info = new FileInfo(path);
            string version = "";
            try { version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion ?? ""; }
            catch { /* the file time still identifies this build */ }
            return name + ":" + version + ":" + info.Length + ":" + info.LastWriteTimeUtc.Ticks;
        }
        return "unknown-build";
    }

    private static string CachePath(string gameFolder, string stamp)
    {
        string root = UserFolders.Get(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
            root = Path.GetTempPath();
        string folder = Path.Combine(root, "BG3 Character Editor", "item-cache");
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(gameFolder + "\n" + stamp)));
        return Path.Combine(folder, key + ".json");
    }

    private static List<GameTemplate>? ReadDiskCache(string gameFolder, string stamp)
    {
        try
        {
            string path = CachePath(gameFolder, stamp);
            if (!File.Exists(path)) return null;
            var cached = JsonSerializer.Deserialize<CachedCatalog>(File.ReadAllText(path));
            if (cached == null || cached.Stamp != stamp || cached.Items == null || cached.Items.Count == 0)
                return null;
            if (cached.Resources != null && cached.Resources.Count > 0)
                ActionResourceCatalog.Remember(cached.Resources);
            else
            {
                try { ActionResourceCatalog.Read(gameFolder); }
                catch { /* item names can still be used if resource names cannot be read */ }
            }
            return cached.Items;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteDiskCache(string gameFolder, string stamp, List<GameTemplate> items)
    {
        try
        {
            string path = CachePath(gameFolder, stamp);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new CachedCatalog
            {
                Stamp = stamp,
                Items = items,
                Resources = ActionResourceCatalog.Snapshot()
            }));
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            // The next search can read the game files again if the cache cannot be written.
        }
    }

    private sealed class CachedCatalog
    {
        public string Stamp { get; set; } = "";
        public List<GameTemplate> Items { get; set; } = new();
        public List<GameActionResource> Resources { get; set; } = new();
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
            if (SkipUnrelatedPackage(name)) continue;
            yield return path;
        }
    }

    private static bool SkipUnrelatedPackage(string name)
    {
        string lower = name.ToLowerInvariant();
        return lower.Contains("texture")
            || lower.Contains("model")
            || lower.Contains("material")
            || lower.Contains("virtualtexture")
            || lower.Contains("lowtex")
            || lower.Contains("icon")
            || lower.Contains("effect")
            || lower.Contains("video")
            || lower.Contains("sound")
            || lower.Contains("voice")
            || lower.StartsWith("assets");
    }

    private static (Dictionary<string, StatsEntry> Stats, Dictionary<string, TemplateEntry> Templates, string? Error) ReadPackage(string pakPath)
    {
        var stats = new Dictionary<string, StatsEntry>(StringComparer.OrdinalIgnoreCase);
        var templates = new Dictionary<string, TemplateEntry>(StringComparer.OrdinalIgnoreCase);
        using var package = new PackageReader().Read(pakPath);
        bool needed = package.Files.Any(file =>
        {
            string name = file.Name.Replace('\\', '/');
            return (name.Contains("/Stats/Generated/Data/", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                || (name.Contains("/RootTemplates/", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".lsf", StringComparison.OrdinalIgnoreCase));
        });
        if (!needed) return (stats, templates, null);

        foreach (var file in package.Files)
        {
            string name = file.Name.Replace('\\', '/');
            if (name.Contains("/Stats/Generated/Data/", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                ReadStats(DecodeText(ReadFile(file)), stats);
            }
            else if (name.Contains("/RootTemplates/", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".lsf", StringComparison.OrdinalIgnoreCase))
            {
                ReadTemplates(ReadFile(file), templates);
            }
        }
        return (stats, templates, null);
    }

    private static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return System.Text.Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    private static byte[] ReadFile(PackagedFileInfo file)
    {
        try
        {
            using var stream = file.CreateContentReader();
            using var output = new MemoryStream();
            stream.CopyTo(output);
            return output.ToArray();
        }
        catch (Exception ex)
        {
            throw new SaveFormatException($"A file inside a game package could not be read. {ex.Message}");
        }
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
            // Names can still fall back to the stats name if localization cannot be read.
        }
        return map;
    }

    private static void ReadTemplates(byte[] bytes, Dictionary<string, TemplateEntry> templates)
    {
        Resource resource;
        try
        {
            using var stream = new MemoryStream(bytes);
            using var reader = new LSFReader(stream);
            resource = reader.Read();
        }
        catch (Exception ex)
        {
            throw new SaveFormatException("A root template file in the game folder could not be read. " + ex.Message);
        }

        var settings = new NodeSerializationSettings();
        foreach (var region in resource.Regions.Values)
            CollectTemplates(region, templates, settings);
    }

    private static void CollectTemplates(Node node, Dictionary<string, TemplateEntry> templates, NodeSerializationSettings settings)
    {
        if (node.Name == "GameObjects")
        {
            string mapKey = Attr(node, "MapKey", settings);
            if (LooksLikeGuid(mapKey))
            {
                string key = NormalizeGuid(mapKey);
                templates[key] = new TemplateEntry
                {
                    MapKey = key,
                    Name = Attr(node, "Name", settings),
                    Parent = NormalizeOptionalGuid(Attr(node, "ParentTemplateId", settings)),
                    Type = Attr(node, "Type", settings),
                    Stats = Attr(node, "Stats", settings),
                    DisplayHandle = Handle(node, "DisplayName"),
                    DisplayText = Attr(node, "DisplayName", settings),
                    MaxStack = ParseInt(Attr(node, "maxStackAmount", settings)),
                    CanPickUp = Attr(node, "CanBePickedUp", settings) is not ("False" or "false" or "0"),
                    StoryItem = Attr(node, "StoryItem", settings) is "True" or "true" or "1",
                    HasCanPickUp = node.Attributes.ContainsKey("CanBePickedUp"),
                    InventoryType = IsTrue(Attr(node, "InventoryType", settings)),
                    HasInventoryType = node.Attributes.ContainsKey("InventoryType"),
                    ContainerAutoAddOnPickup = IsTrue(Attr(node, "ContainerAutoAddOnPickup", settings)),
                    HasContainerAutoAddOnPickup = node.Attributes.ContainsKey("ContainerAutoAddOnPickup"),
                    Icon = Attr(node, "Icon", settings)
                };
            }
        }

        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                CollectTemplates(child, templates, settings);
        }
    }

    private static TemplateEntry ResolveTemplate(TemplateEntry template, Dictionary<string, TemplateEntry> templates)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = template;
        string type = current.Type;
        string stats = current.Stats;
        string handle = current.DisplayHandle;
        string text = current.DisplayText;
        int maxStack = current.MaxStack;
        bool canPickUp = current.CanPickUp;
        bool hasPickUp = current.HasCanPickUp;
        bool story = current.StoryItem;
        bool inventoryType = current.InventoryType;
        bool hasInventoryType = current.HasInventoryType;
        bool autoAdd = current.ContainerAutoAddOnPickup;
        bool hasAutoAdd = current.HasContainerAutoAddOnPickup;
        string icon = current.Icon;
        while (!string.IsNullOrWhiteSpace(current.Parent) && seen.Add(current.Parent) && templates.TryGetValue(current.Parent, out var parent))
        {
            if (string.IsNullOrWhiteSpace(type)) type = parent.Type;
            if (string.IsNullOrWhiteSpace(stats)) stats = parent.Stats;
            if (string.IsNullOrWhiteSpace(handle)) handle = parent.DisplayHandle;
            if (string.IsNullOrWhiteSpace(text)) text = parent.DisplayText;
            if (string.IsNullOrWhiteSpace(icon)) icon = parent.Icon;
            if (maxStack <= 0) maxStack = parent.MaxStack;
            if (!hasPickUp && parent.HasCanPickUp)
            {
                canPickUp = parent.CanPickUp;
                hasPickUp = true;
            }
            if (!hasInventoryType && parent.HasInventoryType)
            {
                inventoryType = parent.InventoryType;
                hasInventoryType = true;
            }
            if (!hasAutoAdd && parent.HasContainerAutoAddOnPickup)
            {
                autoAdd = parent.ContainerAutoAddOnPickup;
                hasAutoAdd = true;
            }
            if (!story) story = parent.StoryItem;
            current = parent;
        }

        return new TemplateEntry
        {
            MapKey = template.MapKey,
            Name = template.Name,
            Parent = template.Parent,
            Type = type,
            Stats = stats,
            DisplayHandle = handle,
            DisplayText = text,
            MaxStack = maxStack,
            CanPickUp = !hasPickUp || canPickUp,
            HasCanPickUp = hasPickUp,
            InventoryType = inventoryType,
            HasInventoryType = hasInventoryType,
            ContainerAutoAddOnPickup = autoAdd,
            HasContainerAutoAddOnPickup = hasAutoAdd,
            StoryItem = story,
            Icon = icon
        };
    }

    private static string DisplayName(TemplateEntry template, Dictionary<string, string> loca)
    {
        if (!string.IsNullOrWhiteSpace(template.DisplayHandle) && loca.TryGetValue(template.DisplayHandle, out var text) && !string.IsNullOrWhiteSpace(text))
            return text;
        if (!string.IsNullOrWhiteSpace(template.DisplayText) && !LooksLikeGuid(template.DisplayText) && !template.DisplayText.StartsWith('h'))
            return template.DisplayText;
        return ItemCatalog.Friendly(template.Stats);
    }

    public static void ReadStats(string text, Dictionary<string, StatsEntry> stats)
    {
        StatsEntry? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("new entry ", StringComparison.Ordinal))
            {
                string name = Unquote(line["new entry ".Length..]);
                if (!stats.TryGetValue(name, out current))
                {
                    current = new StatsEntry { Name = name };
                    stats[name] = current;
                }
            }
            else if (current != null && line.StartsWith("using ", StringComparison.Ordinal))
            {
                current.Parent = Unquote(line["using ".Length..]);
            }
            else if (current != null && line.StartsWith("data ", StringComparison.Ordinal))
            {
                var parts = SplitData(line);
                if (parts != null) current.Values[parts.Value.Key] = parts.Value.Value;
            }
            else if (current != null && line.StartsWith("type ", StringComparison.Ordinal))
            {
                current.Type = Unquote(line["type ".Length..]);
            }
        }

        foreach (var entry in stats.Values)
            FillParent(entry, stats, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private static void FillParent(StatsEntry entry, Dictionary<string, StatsEntry> stats, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(entry.Parent) || !seen.Add(entry.Name)) return;
        if (!stats.TryGetValue(entry.Parent, out var parent) || parent.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase)) return;
        FillParent(parent, stats, seen);
        if (string.IsNullOrWhiteSpace(entry.Type)) entry.Type = parent.Type;
        foreach (var pair in parent.Values)
        {
            if (!entry.Values.ContainsKey(pair.Key))
                entry.Values[pair.Key] = pair.Value;
        }
    }

    private static (string Key, string Value)? SplitData(string line)
    {
        // data "Key" "Value"
        int first = line.IndexOf('"');
        if (first < 0) return null;
        int second = line.IndexOf('"', first + 1);
        if (second < 0) return null;
        int third = line.IndexOf('"', second + 1);
        if (third < 0) return null;
        int fourth = line.IndexOf('"', third + 1);
        if (fourth < 0) return null;
        return (line[(first + 1)..second], line[(third + 1)..fourth]);
    }

    private static string Attr(Node node, string name, NodeSerializationSettings settings)
    {
        if (!node.Attributes.TryGetValue(name, out var attr) || attr.Value == null) return "";
        try
        {
            if (attr.Type == AttributeType.UUID)
                return attr.AsGuid(false).ToString();
            return attr.AsString(settings).Trim();
        }
        catch { return ""; }
    }

    private static bool IsItemType(string type) =>
        type.Equals("item", StringComparison.OrdinalIgnoreCase) || type == "1";

    private static string Handle(Node node, string name)
    {
        if (!node.Attributes.TryGetValue(name, out var attr)) return "";
        if (attr.Value is TranslatedString translated) return translated.Handle ?? "";
        return "";
    }

    private static bool LooksLikeGuid(string text) =>
        Guid.TryParse(text, out _);

    private static string NormalizeGuid(string text) =>
        Guid.Parse(text).ToString();

    private static string NormalizeOptionalGuid(string text) =>
        LooksLikeGuid(text) ? NormalizeGuid(text) : text.Trim();

    private static int ParseInt(string text) =>
        int.TryParse(text, out int value) ? value : 0;

    private static string Unquote(string text)
    {
        text = text.Trim();
        if (text.StartsWith('"') && text.EndsWith('"') && text.Length >= 2)
            return text[1..^1];
        return text;
    }

    private sealed class TemplateEntry
    {
        public string MapKey { get; init; } = "";
        public string Name { get; init; } = "";
        public string Parent { get; init; } = "";
        public string Type { get; init; } = "";
        public string Stats { get; init; } = "";
        public string DisplayHandle { get; init; } = "";
        public string DisplayText { get; init; } = "";
        public int MaxStack { get; init; }
        public bool CanPickUp { get; init; } = true;
        public bool HasCanPickUp { get; init; }
        public bool InventoryType { get; init; }
        public bool HasInventoryType { get; init; }
        public bool ContainerAutoAddOnPickup { get; init; }
        public bool HasContainerAutoAddOnPickup { get; init; }
        public bool StoryItem { get; init; }
        public string Icon { get; init; } = "";
    }

    private static bool IsTrue(string value) =>
        value is "True" or "true" or "1";

    public sealed class StatsEntry
    {
        public string Name { get; init; } = "";
        public string Parent { get; set; } = "";
        public string Type { get; set; } = "";
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string? Value(string key) => Values.TryGetValue(key, out var value) ? value : null;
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
