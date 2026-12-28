using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LSLib.LS;
using LSLib.LS.Enums;

namespace Bg3Editor.Core;

public enum RepairSeverity
{
    Pass,
    Warn,
    Error
}

public sealed class RepairCheckItem
{
    public required string Name { get; init; }
    public required RepairSeverity Severity { get; init; }
    public required string Detail { get; init; }
}

public sealed class SaveModEntry
{
    public required string Name { get; init; }
    public required string Folder { get; init; }
    public required string Uuid { get; init; }
    public required bool BaseGame { get; init; }
}

public sealed class SaveHealthReport
{
    public required string SavePath { get; init; }
    public required List<RepairCheckItem> Checks { get; init; }
    public required List<SaveModEntry> Mods { get; init; }
    public bool HasError => Checks.Any(check => check.Severity == RepairSeverity.Error);
}

public sealed class SaveRepairRequest
{
    public bool RepairHeader { get; set; }
    public int? PlayHours { get; set; }
    public int? PlayMinutes { get; set; }
    public bool ClearLevelCache { get; set; }
    public List<string> RemoveMods { get; } = new();
}

public sealed class SaveRepairResult
{
    public required string BackupFolder { get; init; }
    public required string NewSaveFolder { get; init; }
    public required string NewSaveName { get; init; }
}

/// <summary>
/// Repair (Beta) checks and recovers a damaged save without changing the original.
/// </summary>
public static class SaveRepair
{
    public static SaveHealthReport Check(string sourcePath)
    {
        var checks = new List<RepairCheckItem>();
        var mods = new List<SaveModEntry>();
        string lsvPath;
        try
        {
            lsvPath = SavePaths.ResolveLsv(sourcePath);
        }
        catch (Exception ex)
        {
            checks.Add(Item("Save file", RepairSeverity.Error, ex.Message));
            return new SaveHealthReport { SavePath = sourcePath, Checks = checks, Mods = mods };
        }

        LspkPackage? package = null;
        try
        {
            package = LspkPackage.Read(lsvPath);
            checks.Add(Item("Package", RepairSeverity.Pass, "The .lsv archive opened and its checksum matched."));
        }
        catch (Exception ex)
        {
            checks.Add(Item("Package", RepairSeverity.Error, ex.Message));
            return new SaveHealthReport { SavePath = lsvPath, Checks = checks, Mods = mods };
        }

        CheckRequired(package, "meta.lsf", checks);
        CheckRequired(package, "Globals.lsf", checks);
        CheckRequired(package, "SaveInfo.json", checks);
        CheckHeader(package, checks);
        CheckGlobals(package, checks);
        CheckLevelCache(package, checks);
        CheckMods(package, checks, mods);
        return new SaveHealthReport { SavePath = lsvPath, Checks = checks, Mods = mods };
    }

    public static SaveRepairResult Repair(string sourcePath, SaveRepairRequest request, string? backupRoot = null, string? destinationStoryFolder = null)
    {
        if (!request.RepairHeader && request.PlayHours == null && request.PlayMinutes == null
            && !request.ClearLevelCache && request.RemoveMods.Count == 0)
            throw new SaveFormatException("Choose a Repair (Beta) action before writing a repaired save.");

        string lsvPath = SavePaths.ResolveLsv(sourcePath);
        string sourceFolder = SavePaths.FolderOf(lsvPath);
        var originalBytes = SnapshotFolder(sourceFolder);
        var package = LspkPackage.Read(lsvPath);
        string saveName = SaveNameOf(sourceFolder, lsvPath);

        backupRoot ??= SavePaths.DefaultBackupRoot();
        string stamp = DateTime.Now.ToString("yyyy-MM-dd HHmmss");
        string backupFolder = UniqueBackupFolder(backupRoot, stamp, saveName);
        CopyDirectory(sourceFolder, backupFolder);

        destinationStoryFolder ??= Path.GetDirectoryName(sourceFolder)
            ?? throw new SaveFormatException("Could not find the saves folder.");
        string newSaveName = SaveNames.NextRepairedName(destinationStoryFolder, saveName);
        string prefix = FolderPrefix(sourceFolder);
        string newFolderName = string.IsNullOrEmpty(prefix) ? newSaveName : prefix + "__" + newSaveName;
        string newFolder = Path.Combine(destinationStoryFolder, newFolderName);
        if (Directory.Exists(newFolder) || SaveNames.NameTaken(destinationStoryFolder, newSaveName))
            throw new SaveFormatException("A save with that repaired name already exists. Try again in a moment.");

        Directory.CreateDirectory(newFolder);
        try
        {
            bool changed = false;
            if (request.RepairHeader || request.PlayHours != null || request.PlayMinutes != null)
                changed |= RepairHeader(package, saveName, request);
            if (request.ClearLevelCache)
            {
                if (!ClearLevelCache(package))
                    throw new SaveFormatException("This save has no LevelCache files to remove.");
                changed = true;
            }
            if (request.RemoveMods.Count > 0)
                changed |= RemoveMods(package, request.RemoveMods);
            changed |= WriteSaveName(package, newSaveName);
            if (!changed)
                throw new SaveFormatException("The repair did not change the save, so no repaired copy was kept.");

            byte[] output = package.Write();
            var check = LspkPackage.Read(output);
            if (request.ClearLevelCache && check.Files.Any(file => IsLevelCache(file.Name)))
                throw new SaveFormatException("LevelCache files were still in the repaired save, so it was not kept.");
            if (request.RemoveMods.Count > 0)
            {
                var remaining = ReadMods(check);
                foreach (var removed in request.RemoveMods)
                {
                    if (remaining.Any(mod => Matches(mod, removed)))
                        throw new SaveFormatException("A selected mod reference was still in the repaired save, so it was not kept.");
                }
            }

            string newLsv = Path.Combine(newFolder, newSaveName + ".lsv");
            File.WriteAllBytes(newLsv, output);
            foreach (var file in Directory.GetFiles(sourceFolder))
            {
                string ext = Path.GetExtension(file);
                if (ext.Equals(".lsv", StringComparison.OrdinalIgnoreCase)) continue;
                string destName = ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
                    ? newSaveName + Path.GetExtension(file)
                    : Path.GetFileName(file);
                File.Copy(file, Path.Combine(newFolder, destName), overwrite: false);
            }
        }
        catch
        {
            TryDelete(newFolder);
            throw;
        }

        AssertUnchanged(sourceFolder, originalBytes);
        return new SaveRepairResult
        {
            BackupFolder = backupFolder,
            NewSaveFolder = newFolder,
            NewSaveName = newSaveName
        };
    }

    public static bool IsBaseGameModule(string name, string folder)
    {
        return IsBaseGameName(name) || IsBaseGameName(folder);
    }

    private static bool RepairHeader(LspkPackage package, string saveName, SaveRepairRequest request)
    {
        bool changed = false;
        var header = SaveHeader.Read(package);
        if (request.PlayHours != null || request.PlayMinutes != null)
        {
            if (request.PlayHours == null || request.PlayMinutes == null)
                throw new SaveFormatException("Set playtime with both hours and minutes.");
            int hours = request.PlayHours.Value;
            int minutes = request.PlayMinutes.Value;
            if (hours < 0 || hours > 9999 || minutes < 0 || minutes > 59)
                throw new SaveFormatException("Playtime must be 0 to 9999 hours and 0 to 59 minutes.");
            SaveHeader.WritePlaytime(package, (uint)(hours * 3600 + minutes * 60));
            changed = true;
        }
        else if (request.RepairHeader
            && header.TimeStamp is uint stamp
            && header.CurrentGameTime is uint journal
            && stamp != journal
            && stamp < SaveHeader.OverflowSeconds)
        {
            SaveHeader.WritePlaytime(package, stamp);
            changed = true;
        }

        if (request.RepairHeader)
        {
            changed |= SyncSaveInfo(package, saveName);
            var edits = new SaveEditRequest { SyncHeader = true };
            changed |= SaveHeader.Apply(package, edits);
        }
        return changed;
    }

    private static bool SyncSaveInfo(LspkPackage package, string saveName)
    {
        var file = package.Find("SaveInfo.json");
        JsonObject node;
        if (file == null)
        {
            node = new JsonObject();
        }
        else
        {
            try
            {
                node = JsonNode.Parse(file.Uncompressed) as JsonObject ?? new JsonObject();
            }
            catch (JsonException)
            {
                node = new JsonObject();
            }
        }

        bool changed = file == null;
        string current = node["Save Name"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(current) || current.Any(char.IsControl))
        {
            node["Save Name"] = saveName;
            changed = true;
        }

        var header = SaveHeader.Read(package);
        if (!string.IsNullOrWhiteSpace(header.MetaGameVersion)
            && !string.Equals(node["Game Version"]?.GetValue<string>(), header.MetaGameVersion, StringComparison.Ordinal))
        {
            node["Game Version"] = header.MetaGameVersion;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(header.MetaLevel)
            && !string.Equals(node["Current Level"]?.GetValue<string>(), header.MetaLevel, StringComparison.Ordinal))
        {
            node["Current Level"] = header.MetaLevel;
            changed = true;
        }

        if (!changed && file != null) return false;
        byte[] bytes = Encoding.UTF8.GetBytes(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        if (file == null)
            throw new SaveFormatException("This save has no SaveInfo.json to repair.");
        package.Replace("SaveInfo.json", bytes);
        return true;
    }

    private static bool ClearLevelCache(LspkPackage package)
    {
        var names = package.Files.Where(file => IsLevelCache(file.Name)).Select(file => file.Name).ToList();
        if (names.Count == 0) return false;
        foreach (string name in names)
            package.Remove(name);
        return true;
    }

    private static bool RemoveMods(LspkPackage package, IReadOnlyList<string> selected)
    {
        var metaFile = package.Require("meta.lsf");
        using var input = new MemoryStream(metaFile.Uncompressed);
        using var reader = new LSFReader(input);
        var resource = reader.Read();
        var settings = new NodeSerializationSettings();
        int removed = 0;
        foreach (var region in resource.Regions.Values)
            removed += RemoveSelectedMods(region, selected, settings);
        if (removed == 0)
            throw new SaveFormatException("None of the selected user mods were found in meta.lsf.");

        using var output = new MemoryStream();
        var writer = new LSFWriter(output);
        writer.Version = (LSFVersion)BinaryUtil.U32(metaFile.Uncompressed, 4);
        writer.Compression = LSLib.LS.CompressionMethod.Zstd;
        writer.Write(resource);
        package.Replace("meta.lsf", output.ToArray());
        return true;
    }

    private static int RemoveSelectedMods(Node node, IReadOnlyList<string> selected, NodeSerializationSettings settings)
    {
        int removed = 0;
        if (node.Children.TryGetValue("ModuleShortDesc", out var mods))
        {
            for (int i = mods.Count - 1; i >= 0; i--)
            {
                var entry = ReadMod(mods[i], settings);
                if (entry.BaseGame) continue;
                if (!selected.Any(choice => Matches(entry, choice))) continue;
                mods.RemoveAt(i);
                removed++;
            }
        }
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                removed += RemoveSelectedMods(child, selected, settings);
        }
        return removed;
    }

    private static void CheckRequired(LspkPackage package, string name, List<RepairCheckItem> checks)
    {
        if (package.Find(name) == null)
            checks.Add(Item(name, RepairSeverity.Error, "This save is missing " + name + "."));
        else
            checks.Add(Item(name, RepairSeverity.Pass, name + " is present."));
    }

    private static void CheckHeader(LspkPackage package, List<RepairCheckItem> checks)
    {
        var info = package.Find("SaveInfo.json");
        if (info != null)
        {
            try
            {
                using var doc = JsonDocument.Parse(info.Uncompressed);
                string name = doc.RootElement.TryGetProperty("Save Name", out var saveName) ? saveName.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(name))
                    checks.Add(Item("Display name", RepairSeverity.Warn, "SaveInfo.json has no save name."));
                else
                    checks.Add(Item("Display name", RepairSeverity.Pass, "SaveInfo.json names the save."));
            }
            catch (Exception ex)
            {
                checks.Add(Item("SaveInfo.json", RepairSeverity.Error, "SaveInfo.json could not be read. " + ex.Message));
            }
        }

        try
        {
            var header = SaveHeader.Read(package);
            if (header.Issues.Count == 0)
                checks.Add(Item("Header", RepairSeverity.Pass, "SaveInfo.json and meta.lsf agree."));
            else
            {
                foreach (var issue in header.Issues)
                    checks.Add(Item(issue.Field, RepairSeverity.Warn, issue.Message));
            }
        }
        catch (Exception ex)
        {
            checks.Add(Item("Header", RepairSeverity.Error, "The save header could not be read. " + ex.Message));
        }
    }

    private static void CheckGlobals(LspkPackage package, List<RepairCheckItem> checks)
    {
        var globalsFile = package.Find("Globals.lsf");
        if (globalsFile == null) return;
        try
        {
            var globals = LsfDocument.Read(globalsFile.Uncompressed);
            var blob = NewAgeBlob.FromGlobals(globals);
            blob.VerifyChecksum();
            checks.Add(Item("Globals.lsf", RepairSeverity.Pass, "Globals.lsf and the character block parsed."));
        }
        catch (Exception ex)
        {
            checks.Add(Item("Globals.lsf", RepairSeverity.Error, "Globals.lsf could not be parsed. " + ex.Message));
        }
    }

    private static void CheckLevelCache(LspkPackage package, List<RepairCheckItem> checks)
    {
        var caches = package.Files.Where(file => IsLevelCache(file.Name)).ToList();
        if (caches.Count == 0)
        {
            checks.Add(Item("LevelCache", RepairSeverity.Pass, "This save has no LevelCache files."));
            return;
        }

        long bytes = caches.Sum(file => (long)file.Uncompressed.Length);
        checks.Add(Item("LevelCache", RepairSeverity.Pass,
            caches.Count + " LevelCache file(s), " + bytes + " bytes. Removing them lets the game rebuild the level cache."));
    }

    private static void CheckMods(LspkPackage package, List<RepairCheckItem> checks, List<SaveModEntry> mods)
    {
        try
        {
            mods.AddRange(ReadMods(package));
            int user = mods.Count(mod => !mod.BaseGame);
            checks.Add(Item("Mods", RepairSeverity.Pass,
                mods.Count + " module(s) in meta.lsf, including " + user + " user mod(s)."));
        }
        catch (Exception ex)
        {
            checks.Add(Item("Mods", RepairSeverity.Error, "The meta.lsf mod list could not be read. " + ex.Message));
        }
    }

    public static List<SaveModEntry> ReadMods(LspkPackage package)
    {
        var metaFile = package.Find("meta.lsf")
            ?? throw new SaveFormatException("This save is missing meta.lsf.");
        using var input = new MemoryStream(metaFile.Uncompressed);
        using var reader = new LSFReader(input);
        var resource = reader.Read();
        var settings = new NodeSerializationSettings();
        var mods = new List<SaveModEntry>();
        foreach (var region in resource.Regions.Values)
            CollectMods(region, settings, mods);
        return mods;
    }

    private static void CollectMods(Node node, NodeSerializationSettings settings, List<SaveModEntry> mods)
    {
        if (node.Name == "ModuleShortDesc")
            mods.Add(ReadMod(node, settings));
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                CollectMods(child, settings, mods);
        }
    }

    private static SaveModEntry ReadMod(Node node, NodeSerializationSettings settings)
    {
        string name = Attr(node, "Name", settings);
        string folder = Attr(node, "Folder", settings);
        string uuid = Attr(node, "UUID", settings);
        return new SaveModEntry
        {
            Name = name,
            Folder = folder,
            Uuid = uuid,
            BaseGame = IsBaseGameModule(name, folder)
        };
    }

    private static string Attr(Node node, string name, NodeSerializationSettings settings) =>
        node.Attributes.TryGetValue(name, out var value) ? value.AsString(settings) : "";

    private static bool Matches(SaveModEntry mod, string choice) =>
        mod.Name.Equals(choice, StringComparison.OrdinalIgnoreCase)
        || mod.Folder.Equals(choice, StringComparison.OrdinalIgnoreCase)
        || mod.Uuid.Equals(choice, StringComparison.OrdinalIgnoreCase);

    private static bool IsBaseGameName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Equals("Gustav", StringComparison.OrdinalIgnoreCase)
            || value.Equals("GustavDev", StringComparison.OrdinalIgnoreCase)
            || value.Equals("GustavX", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Shared", StringComparison.OrdinalIgnoreCase)
            || value.Equals("SharedDev", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Honour", StringComparison.OrdinalIgnoreCase))
            return true;
        return value.StartsWith("DiceSet_", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLevelCache(string name) =>
        name.Replace('\\', '/').StartsWith("LevelCache/", StringComparison.OrdinalIgnoreCase);

    private static bool WriteSaveName(LspkPackage package, string newSaveName)
    {
        var file = package.Find("SaveInfo.json");
        if (file == null) return false;
        JsonObject node;
        try
        {
            node = JsonNode.Parse(file.Uncompressed) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            node = new JsonObject();
        }
        node["Save Name"] = newSaveName;
        package.Replace("SaveInfo.json", Encoding.UTF8.GetBytes(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
        return true;
    }

    private static RepairCheckItem Item(string name, RepairSeverity severity, string detail) =>
        new() { Name = name, Severity = severity, Detail = detail };

    private static string SaveNameOf(string folder, string lsvPath)
    {
        string folderName = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        int split = folderName.IndexOf("__", StringComparison.Ordinal);
        if (split >= 0 && split + 2 < folderName.Length) return folderName[(split + 2)..];
        return Path.GetFileNameWithoutExtension(lsvPath);
    }

    private static string FolderPrefix(string folder)
    {
        string name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        int split = name.IndexOf("__", StringComparison.Ordinal);
        return split > 0 ? name[..split] : "";
    }

    private static string UniqueBackupFolder(string backupRoot, string stamp, string saveName)
    {
        Directory.CreateDirectory(backupRoot);
        string baseName = stamp + " " + Sanitize(saveName);
        string folder = Path.Combine(backupRoot, baseName);
        int extra = 2;
        while (Directory.Exists(folder))
        {
            folder = Path.Combine(backupRoot, baseName + " " + extra);
            extra++;
        }
        return folder;
    }

    private static string Sanitize(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "Save" : name;
    }

    private static Dictionary<string, byte[]> SnapshotFolder(string folder)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            map[Path.GetRelativePath(folder, file)] = File.ReadAllBytes(file);
        return map;
    }

    private static void AssertUnchanged(string folder, Dictionary<string, byte[]> original)
    {
        var now = SnapshotFolder(folder);
        if (now.Count != original.Count)
            throw new SaveFormatException("The original save folder changed while writing. Nothing else was kept.");
        foreach (var pair in original)
        {
            if (!now.TryGetValue(pair.Key, out var bytes) || !bytes.AsSpan().SequenceEqual(pair.Value))
                throw new SaveFormatException("The original save was changed. That should never happen, so the repair was stopped.");
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: false);
        }
    }

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { /* keep the repair error */ }
    }
}
