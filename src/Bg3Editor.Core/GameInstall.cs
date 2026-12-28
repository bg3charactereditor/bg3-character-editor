using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Bg3Editor.Core;

/// <summary>
/// Finds the player's Baldur's Gate 3 install. Nothing from the game is stored
/// in this editor.
/// </summary>
public static class GameInstall
{
    public const string SteamAppId = "1086940";
    public const string GogGameId = "1456460669";
    private static readonly string[] GameFolderNames = ["Baldurs Gate 3", "Baldur's Gate 3"];

    internal static readonly object Gate = new();
    internal static string? SettingsDirectoryOverride { get; set; }
    internal static IReadOnlyList<string>? SteamRootOverride { get; set; }
    internal static IReadOnlyList<string>? GogFolderOverride { get; set; }
    internal static bool SkipRegistry { get; set; }

    public static string? Find(string? preferred = null)
    {
        lock (Gate)
        {
            string? resolved = ResolveGameFolder(preferred);
            if (resolved != null) return resolved;

            resolved = ResolveGameFolder(ReadSavedGameFolderUnlocked());
            if (resolved != null) return resolved;

            foreach (var library in SteamLibrariesUnlocked())
            {
                resolved = FindInSteamLibrary(library);
                if (resolved != null) return resolved;
            }

            foreach (var folder in GogFolders())
            {
                resolved = ResolveGameFolder(folder);
                if (resolved != null) return resolved;
            }

            return null;
        }
    }

    public static bool LooksLikeGameFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        string data = DataFolder(path);
        return File.Exists(Path.Combine(data, "Gustav.pak"))
            || File.Exists(Path.Combine(data, "Shared.pak"))
            || Directory.Exists(Path.Combine(data, "Localization"));
    }

    public static string DataFolder(string gameFolder)
    {
        string data = Path.Combine(gameFolder, "Data");
        return Directory.Exists(data) ? data : gameFolder;
    }

    public static string? ResolveGameFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string trimmed = path.Trim().Trim('"');
        if (trimmed.Length == 0) return null;

        if (LooksLikeGameFolder(trimmed))
            return Path.GetFullPath(trimmed);

        try
        {
            string? parent = Directory.GetParent(trimmed)?.FullName;
            if (LooksLikeGameFolder(parent))
                return Path.GetFullPath(parent!);
        }
        catch
        {
            // A missing parent is not a game folder.
        }

        foreach (var name in GameFolderNames)
        {
            string child = Path.Combine(trimmed, name);
            if (LooksLikeGameFolder(child))
                return Path.GetFullPath(child);

            string steamChild = Path.Combine(trimmed, "steamapps", "common", name);
            if (LooksLikeGameFolder(steamChild))
                return Path.GetFullPath(steamChild);

            string commonChild = Path.Combine(trimmed, "common", name);
            if (LooksLikeGameFolder(commonChild))
                return Path.GetFullPath(commonChild);
        }

        return null;
    }

    public static IEnumerable<string> SteamLibraries()
    {
        lock (Gate)
            return SteamLibrariesUnlocked();
    }

    private static List<string> SteamLibrariesUnlocked()
    {
        var roots = new List<string>();
        void Add(string? path)
        {
            string? normalized = NormalizePath(path);
            if (normalized == null) return;
            if (!roots.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                roots.Add(normalized);
        }

        if (SteamRootOverride != null)
        {
            foreach (var root in SteamRootOverride)
                Add(root);
        }
        else
        {
            foreach (var root in SteamInstallRoots())
                Add(root);
        }

        foreach (var root in roots.ToList())
        {
            foreach (var vdf in new[]
            {
                Path.Combine(root, "steamapps", "libraryfolders.vdf"),
                Path.Combine(root, "libraryfolders.vdf")
            })
            {
                if (!File.Exists(vdf)) continue;
                try
                {
                    foreach (var library in ParseLibraryFolders(File.ReadAllText(vdf)))
                        Add(library);
                }
                catch
                {
                    // An unreadable library list is skipped so other roots still load.
                }
            }
        }

        return roots;
    }

    public static List<string> ParseLibraryFolders(string text)
    {
        var libraries = new List<string>();
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string normalized = path.Trim().Trim('"').Replace(@"\\", @"\");
            if (normalized.Length == 0) return;
            if (!libraries.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                libraries.Add(normalized);
        }

        foreach (Match match in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
            Add(match.Groups[1].Value);

        foreach (Match match in Regex.Matches(text, "\"(\\d+)\"\\s+\"((?:[A-Za-z]:[\\\\/]|\\\\\\\\|/)[^\"]*)\""))
            Add(match.Groups[2].Value);

        return libraries;
    }

    public static void RememberGameFolder(string gameFolder)
    {
        lock (Gate)
        {
            string? resolved = ResolveGameFolder(gameFolder);
            if (resolved == null)
                throw new SaveFormatException("That folder does not look like a Baldur's Gate 3 install.");

            string directory = SettingsDirectory();
            Directory.CreateDirectory(directory);
            File.WriteAllText(SavedGameFolderFile(), resolved);
        }
    }

    public static string? ReadSavedGameFolder()
    {
        lock (Gate)
            return ReadSavedGameFolderUnlocked();
    }

    private static string? ReadSavedGameFolderUnlocked()
    {
        try
        {
            string path = SavedGameFolderFile();
            if (!File.Exists(path)) return null;
            string text = File.ReadAllText(path).Trim().Trim('"');
            return text.Length == 0 ? null : text;
        }
        catch
        {
            return null;
        }
    }

    internal static string SettingsDirectory()
    {
        if (!string.IsNullOrWhiteSpace(SettingsDirectoryOverride))
            return SettingsDirectoryOverride;

        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
            root = Path.GetTempPath();
        return Path.Combine(root, "BG3 Character Editor");
    }

    internal static string SavedGameFolderFile() =>
        Path.Combine(SettingsDirectory(), "game-folder.txt");

    private static IEnumerable<string> SteamInstallRoots()
    {
        var roots = new List<string>();
        void Add(string? path)
        {
            string? normalized = NormalizePath(path);
            if (normalized == null) return;
            if (!roots.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                roots.Add(normalized);
        }

        if (!SkipRegistry && OperatingSystem.IsWindows())
        {
            foreach (var path in ReadSteamRegistryPaths())
                Add(path);
        }

        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam"));
        return roots;
    }

    private static IEnumerable<string> GogFolders()
    {
        var folders = new List<string>();
        void Add(string? path)
        {
            string? normalized = NormalizePath(path);
            if (normalized == null) return;
            if (!folders.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                folders.Add(normalized);
        }

        if (GogFolderOverride != null)
        {
            foreach (var folder in GogFolderOverride)
                Add(folder);
            return folders;
        }

        if (!SkipRegistry && OperatingSystem.IsWindows())
        {
            foreach (var path in ReadGogRegistryPaths())
                Add(path);
        }

        foreach (var programFiles in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        })
        {
            if (string.IsNullOrWhiteSpace(programFiles)) continue;
            foreach (var name in GameFolderNames)
            {
                Add(Path.Combine(programFiles, "GOG Galaxy", "Games", name));
                Add(Path.Combine(programFiles, "GOG Games", name));
            }
        }

        return folders;
    }

    private static string? FindInSteamLibrary(string library)
    {
        string? manifest = ReadSteamInstallDir(Path.Combine(library, "steamapps", "appmanifest_" + SteamAppId + ".acf"));
        if (!string.IsNullOrWhiteSpace(manifest))
        {
            string? resolved = ResolveGameFolder(Path.Combine(library, "steamapps", "common", manifest));
            if (resolved != null) return resolved;
        }

        foreach (var name in GameFolderNames)
        {
            string? resolved = ResolveGameFolder(Path.Combine(library, "steamapps", "common", name));
            if (resolved != null) return resolved;
        }

        return null;
    }

    private static string? ReadSteamInstallDir(string manifestPath)
    {
        try
        {
            if (!File.Exists(manifestPath)) return null;
            Match match = Regex.Match(File.ReadAllText(manifestPath), "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : null;
        }
        catch
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static IEnumerable<string> ReadSteamRegistryPaths()
    {
        var paths = new List<string>();
        AddRegistryValue(paths, RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath");
        AddRegistryValue(paths, RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath");
        AddRegistryValue(paths, RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath");
        AddRegistryValue(paths, RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
        return paths;
    }

    [SupportedOSPlatform("windows")]
    private static IEnumerable<string> ReadGogRegistryPaths()
    {
        var paths = new List<string>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            AddRegistryValue(paths, RegistryHive.LocalMachine, view, @"SOFTWARE\GOG.com\Games\" + GogGameId, "path");
            AddRegistryValue(paths, RegistryHive.LocalMachine, view, @"SOFTWARE\WOW6432Node\GOG.com\Games\" + GogGameId, "path");
            AddRegistryValue(paths, RegistryHive.CurrentUser, view, @"SOFTWARE\GOG.com\Games\" + GogGameId, "path");
            AddRegistryValue(paths, RegistryHive.LocalMachine, view, @"SOFTWARE\GOG.com\GalaxyClient\games\" + GogGameId, "path");
            AddRegistryValue(paths, RegistryHive.LocalMachine, view, @"SOFTWARE\WOW6432Node\GOG.com\GalaxyClient\games\" + GogGameId, "path");
        }
        return paths;
    }

    [SupportedOSPlatform("windows")]
    private static void AddRegistryValue(List<string> paths, RegistryHive hive, RegistryView view, string key, string name)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var sub = baseKey.OpenSubKey(key);
            if (sub?.GetValue(name) is string value && !string.IsNullOrWhiteSpace(value))
                paths.Add(value);
        }
        catch
        {
            // A missing or unreadable registry key is skipped.
        }
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string trimmed = path.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar);
        if (trimmed.Length == 0) return null;
        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch
        {
            return trimmed;
        }
    }
}
