using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LSLib.LS;

namespace Bg3Editor.Core;

public enum HonourBackupOutcome
{
    /// <summary>The saves folder does not exist.</summary>
    SavesFolderMissing,
    /// <summary>The saves folder exists but holds no Honour Mode run.</summary>
    NoHonourSaves,
    /// <summary>At least one Honour run was copied and verified.</summary>
    BackedUp,
    /// <summary>Every Honour run is identical to its latest verified backup.</summary>
    AlreadyBackedUp,
    /// <summary>At least one Honour run could not be backed up.</summary>
    CouldNotBackUp
}

public sealed class HonourRunResult
{
    public required string RunFolderName { get; init; }
    public required HonourBackupOutcome Outcome { get; init; }
    public string Reason { get; init; } = "";
    /// <summary>The dated backup folder that holds this run after the scan, when there is one.</summary>
    public string? BackupFolder { get; init; }
}

public sealed class HonourBackupReport
{
    public required HonourBackupOutcome Outcome { get; init; }
    public required string Message { get; init; }
    public required string BackupRoot { get; init; }
    public string? NewBackupFolder { get; init; }
    public List<HonourRunResult> Runs { get; } = new();
    public bool ProfileCopied { get; set; }
    public string ProfileNote { get; set; } = "";
}

/// <summary>
/// Copies Honour Mode saves into a dated backup folder each time the editor opens.
/// The originals are only ever opened for reading, with shared access, and are never changed.
/// Backups are never overwritten. Each Honour run keeps its 10 newest verified backups; when a new one is made,
/// the oldest beyond 10 are moved to the Recycle Bin (the Trash on other systems), never deleted permanently.
/// </summary>
public static class HonourSaveBackup
{
    public const string BackupSubfolder = "Honour Mode Backups";
    public const string SaveFileName = "HonourMode.lsv";
    public const string ProfileFileName = "profile8.lsf";
    private const string RecordSuffix = ".backup-record.json";
    private const string PartialPrefix = ".incomplete-";
    private const int Attempts = 3;

    /// <summary>The game names a single-save Honour run "&lt;GameSessionID&gt;__HonourMode".</summary>
    private static readonly Regex RunFolderPattern = new(
        @"^(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})__HonourMode$",
        RegexOptions.CultureInvariant);

    private static readonly Regex DatedFolderPattern = new(
        @"^\d{4}-\d{2}-\d{2} \d{6}( \(\d+\))?$", RegexOptions.CultureInvariant);

    internal static bool IsDatedName(string name) => DatedFolderPattern.IsMatch(name);

    /// <summary>
    /// Where the Honour backups go: a subfolder of the editor's usual backup folder
    /// (Documents\BG3 Editor Backups). If Documents is redirected into OneDrive, the
    /// backups go under the local application data folder instead, which is not synced.
    /// </summary>
    public static string DefaultBackupRoot()
    {
        string documents = UserFolders.Get(Environment.SpecialFolder.MyDocuments);
        string root;
        if (!string.IsNullOrWhiteSpace(documents) && !IsOneDrivePath(documents))
        {
            root = SavePaths.DefaultBackupRoot();
        }
        else
        {
            string local = UserFolders.Get(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local)) local = Path.GetTempPath();
            root = Path.Combine(local, "BG3 Character Editor", "BG3 Editor Backups");
        }
        return Path.Combine(root, BackupSubfolder);
    }

    public static bool IsOneDrivePath(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); } catch { full = path; }
        foreach (var part in full.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (part.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)) return true;
        }
        foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            string? root = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(root)) continue;
            try
            {
                string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if ((full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).StartsWith(r, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch { }
        }
        return false;
    }

    /// <summary>profile8.lsf sits in PlayerProfiles\Public, two folders above Savegames\Story.</summary>
    public static string? FindProfile(string storyFolder)
    {
        try
        {
            var story = new DirectoryInfo(Path.GetFullPath(storyFolder));
            var candidates = new List<string>();
            if (story.Parent?.Parent != null)
                candidates.Add(Path.Combine(story.Parent.Parent.FullName, ProfileFileName));
            candidates.Add(HonourProfile.DefaultPath());
            foreach (var c in candidates)
                if (File.Exists(c)) return c;
        }
        catch { }
        return null;
    }

    public static HonourBackupReport Run(string storyFolder, string? backupRoot = null, string? profilePath = null)
        => Run(storyFolder, backupRoot, profilePath, null);

    internal static HonourBackupReport Run(string storyFolder, string? backupRoot, string? profilePath, Action<string>? duringCopy)
    {
        backupRoot ??= DefaultBackupRoot();
        var runs = new List<HonourRunResult>();
        HonourBackupReport Finish(HonourBackupOutcome outcome, string message, string? newFolder = null) 
        {
            var report = new HonourBackupReport { Outcome = outcome, Message = message, BackupRoot = backupRoot, NewBackupFolder = newFolder };
            report.Runs.AddRange(runs);
            return report;
        }

        if (string.IsNullOrWhiteSpace(storyFolder) || !Directory.Exists(storyFolder))
            return Finish(HonourBackupOutcome.SavesFolderMissing, "Honour Mode backup: the saves folder was not found.");

        List<string> honourFolders;
        try
        {
            honourFolders = Directory.GetDirectories(storyFolder)
                .Where(d => RunFolderPattern.IsMatch(Path.GetFileName(d)))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            return Finish(HonourBackupOutcome.CouldNotBackUp, "Honour Mode backup: could not back up (the saves folder could not be read: " + Short(ex) + ").");
        }

        var confirmed = new List<(string Folder, string Name, string? Leader)>();
        var leaders = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in honourFolders)
        {
            string name = Path.GetFileName(folder);
            string lsv = Path.Combine(folder, SaveFileName);
            if (!File.Exists(lsv))
            {
                // A folder with the Honour name but no HonourMode.lsv yet (or any more) is not copied.
                bool anyLsv;
                try { anyLsv = Directory.GetFiles(folder, "*.lsv").Length > 0; } catch { anyLsv = false; }
                if (anyLsv)
                    runs.Add(new HonourRunResult { RunFolderName = name, Outcome = HonourBackupOutcome.CouldNotBackUp, Reason = "HonourMode.lsv is missing" });
                continue;
            }
            var check = CheckSingleSaveHonour(lsv, RunFolderPattern.Match(name).Groups["id"].Value, out string? leader);
            if (check == HonourCheck.NotHonour) continue;
            if (check == HonourCheck.Unreadable)
            {
                runs.Add(new HonourRunResult { RunFolderName = name, Outcome = HonourBackupOutcome.CouldNotBackUp, Reason = "the save could not be read" });
                continue;
            }
            confirmed.Add((folder, name, leader));
            leaders[name] = leader;
        }

        var profileNotes = new List<string>();
        if (confirmed.Count == 0 && runs.Count == 0)
            return Finish(HonourBackupOutcome.NoHonourSaves, "Honour Mode backup: no Honour Mode saves found.");

        // Work out which runs need a new copy.
        var toCopy = new List<(string Folder, string Name, Snapshot Before)>();
        foreach (var (folder, name, _) in confirmed)
        {
            try
            {
                var now = SnapshotFolder(folder);
                var latest = LatestVerifiedBackup(backupRoot, name, SessionOf(name));
                if (latest != null && SameContent(now, latest.Value.Files))
                {
                    runs.Add(new HonourRunResult { RunFolderName = name, Outcome = HonourBackupOutcome.AlreadyBackedUp, BackupFolder = latest.Value.Folder });
                    continue;
                }
                toCopy.Add((folder, name, now));
            }
            catch (Exception ex)
            {
                runs.Add(new HonourRunResult { RunFolderName = name, Outcome = HonourBackupOutcome.CouldNotBackUp, Reason = ReasonFor(ex) });
            }
        }

        string? dated = null;
        var pruned = new HonourBackupRetention.PruneResult();
        foreach (var t in toCopy)
        {
            string? failure = null;
            Snapshot? done = null;
            string partial = "";
            string group;
            try
            {
                Directory.CreateDirectory(backupRoot);
                var known = HonourBackupRetention.Find(backupRoot, t.Name, SessionOf(t.Name), IsVerifiedCopy);
                group = HonourBackupRetention.GroupFolderFor(backupRoot, known, leaders.GetValueOrDefault(t.Name));
                partial = Path.Combine(group, PartialPrefix + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(partial);
            }
            catch (Exception ex)
            {
                runs.Add(new HonourRunResult { RunFolderName = t.Name, Outcome = HonourBackupOutcome.CouldNotBackUp, Reason = ReasonFor(ex) });
                continue;
            }

            for (int attempt = 1; attempt <= Attempts; attempt++)
            {
                string target = Path.Combine(partial, t.Name);
                try
                {
                    if (Directory.Exists(target)) DeleteOwnPartial(target);
                    var before = attempt == 1 ? t.Before : SnapshotFolder(t.Folder);
                    CopyFolder(t.Folder, target);
                    duringCopy?.Invoke(t.Folder);
                    var copiedFiles = SnapshotFolder(target);
                    var after = SnapshotFolder(t.Folder);
                    if (!SameSnapshot(before, after) || !SameContent(after, copiedFiles))
                    {
                        failure = "the game was saving at that moment";
                        Thread.Sleep(400);
                        continue;
                    }
                    done = copiedFiles;
                    failure = null;
                    break;
                }
                catch (Exception ex)
                {
                    failure = ReasonFor(ex);
                    if (IsDiskFull(ex) || ex is UnauthorizedAccessException) break;
                    Thread.Sleep(400);
                }
            }

            if (done == null)
            {
                try { DeleteOwnPartial(partial); } catch { }
                RemoveGroupIfEmpty(group);
                runs.Add(new HonourRunResult { RunFolderName = t.Name, Outcome = HonourBackupOutcome.CouldNotBackUp, Reason = failure ?? "unknown error" });
                continue;
            }

            string finished;
            try
            {
                profilePath ??= FindProfile(storyFolder);
                string profileNote = CopyProfile(profilePath, partial);
                finished = MovePartialToDatedFolder(group, partial);
                WriteRecord(Path.Combine(finished, t.Name), t.Name, done);
                // Make sure the finished backup reads back as verified before anything older is touched.
                if (!IsVerifiedCopy(Path.Combine(finished, t.Name), RecordPath(Path.Combine(finished, t.Name))))
                    throw new IOException("The new backup could not be verified.");
                runs.Add(new HonourRunResult { RunFolderName = t.Name, Outcome = HonourBackupOutcome.BackedUp, BackupFolder = finished });
                dated = finished;
                profileNotes.Add(profileNote);
            }
            catch (Exception ex)
            {
                try { DeleteOwnPartial(partial); } catch { }
                RemoveGroupIfEmpty(group);
                runs.Add(new HonourRunResult { RunFolderName = t.Name, Outcome = HonourBackupOutcome.CouldNotBackUp, Reason = ReasonFor(ex) });
                continue;
            }

            // Only now, with the new backup finished and verified, trim this run to its 10 newest verified backups.
            try
            {
                var after = HonourBackupRetention.Find(backupRoot, t.Name, SessionOf(t.Name), IsVerifiedCopy);
                var p = HonourBackupRetention.Prune(backupRoot, after);
                pruned.Moved += p.Moved;
                pruned.LeftInPlace += p.LeftInPlace;
                pruned.SkippedShared += p.SkippedShared;
            }
            catch
            {
                pruned.LeftInPlace++;
            }
        }

        var built = BuildMessage(runs, backupRoot, dated, pruned);
        built.ProfileCopied = profileNotes.Count > 0 && profileNotes.All(n => n.Length == 0);
        built.ProfileNote = string.Join("; ", profileNotes.Where(n => n.Length > 0).Distinct());
        return built;
    }

    /// <summary>Removes a run folder only when it is completely empty, so a failed first backup leaves nothing behind.</summary>
    private static void RemoveGroupIfEmpty(string group)
    {
        try
        {
            if (Directory.Exists(group) && !Directory.EnumerateFileSystemEntries(group).Any())
                Directory.Delete(group, recursive: false);
        }
        catch { }
    }

    private static string SessionOf(string runFolderName) =>
        RunFolderPattern.Match(runFolderName) is { Success: true } m ? m.Groups["id"].Value : runFolderName;


    private static HonourBackupReport BuildMessage(List<HonourRunResult> runs, string backupRoot, string? dated, HonourBackupRetention.PruneResult? pruned = null)
    {
        int backed = runs.Count(r => r.Outcome == HonourBackupOutcome.BackedUp);
        int same = runs.Count(r => r.Outcome == HonourBackupOutcome.AlreadyBackedUp);
        var failed = runs.Where(r => r.Outcome == HonourBackupOutcome.CouldNotBackUp).ToList();
        string message;
        HonourBackupOutcome outcome;
        if (failed.Count > 0)
        {
            outcome = HonourBackupOutcome.CouldNotBackUp;
            string reasons = string.Join("; ", failed.Select(f => f.Reason).Distinct());
            message = $"Honour Mode backup: could not back up {failed.Count} Honour save(s) ({reasons}).";
            if (backed > 0) message += $" {backed} backed up.";
        }
        else if (backed > 0)
        {
            outcome = HonourBackupOutcome.BackedUp;
            message = backed == 1 ? "Honour Mode backup: backed up 1 Honour save." : $"Honour Mode backup: backed up {backed} Honour saves.";
            if (same > 0) message += $" {same} already backed up.";
        }
        else
        {
            outcome = HonourBackupOutcome.AlreadyBackedUp;
            message = "Honour Mode backup: already backed up (nothing changed).";
        }
        if (pruned != null && pruned.Moved > 0)
            message += pruned.Moved == 1
                ? " 1 older backup moved to " + RecycleName + "."
                : $" {pruned.Moved} older backups moved to " + RecycleName + ".";
        if (pruned != null && pruned.LeftInPlace > 0)
            message += pruned.LeftInPlace == 1
                ? " 1 older backup could not be moved to " + RecycleName + " and was left in place."
                : $" {pruned.LeftInPlace} older backups could not be moved to " + RecycleName + " and were left in place.";
        var report = new HonourBackupReport { Outcome = outcome, Message = message, BackupRoot = backupRoot, NewBackupFolder = dated };
        report.Runs.AddRange(runs);
        return report;
    }

    private static string RecycleName => OperatingSystem.IsWindows() ? "the Recycle Bin" : "the Trash";

    /// <summary>The same recognition the backup uses: meta.lsf has SaveGameType 3 and a GameSessionID matching the folder.</summary>
    internal static bool IsConfirmedHonourRun(string lsv, string folderId) =>
        CheckSingleSaveHonour(lsv, folderId, out _) == HonourCheck.Honour;

    private enum HonourCheck { Honour, NotHonour, Unreadable }

    /// <summary>
    /// Reads only the small meta.lsf inside the save. A single-save Honour run has
    /// SaveGameType 3 and its GameSessionID matches the folder name. The Honour ruleset
    /// alone is not enough, because a normal save can use it too.
    /// </summary>
    private static HonourCheck CheckSingleSaveHonour(string lsv, string folderId, out string? leaderName)
    {
        leaderName = null;
        byte[]? meta;
        try
        {
            var index = PackageIndex.Read(lsv);
            meta = index.ReadFile("meta.lsf");
        }
        catch (SaveFormatException)
        {
            return HonourCheck.Unreadable;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return HonourCheck.Unreadable;
        }
        catch
        {
            return HonourCheck.Unreadable;
        }
        if (meta == null) return HonourCheck.Unreadable;
        try
        {
            using var input = new MemoryStream(meta);
            using var reader = new LSFReader(input);
            var resource = reader.Read();
            string? type = null;
            string? session = null;
            string? leader = null;
            var settings = new NodeSerializationSettings();
            void Walk(Node node)
            {
                if (node.Attributes.TryGetValue("SaveGameType", out var t)) type ??= t.AsString(settings);
                if (node.Attributes.TryGetValue("GameSessionID", out var s)) session ??= s.AsString(settings);
                if (node.Attributes.TryGetValue("LeaderName", out var l)) leader ??= l.AsString(settings);
                foreach (var children in node.Children.Values)
                    foreach (var child in children)
                        Walk(child);
            }
            foreach (var region in resource.Regions.Values) Walk(region);
            if (type == null) return HonourCheck.Unreadable;
            leaderName = leader;
            if (type.Trim() != "3") return HonourCheck.NotHonour;
            if (!string.IsNullOrEmpty(session) && !session.Equals(folderId, StringComparison.OrdinalIgnoreCase))
                return HonourCheck.NotHonour;
            return HonourCheck.Honour;
        }
        catch
        {
            return HonourCheck.Unreadable;
        }
    }

    private sealed record FileState(long Size, DateTime WriteUtc, string Hash);

    private sealed class Snapshot : Dictionary<string, FileState>
    {
        public Snapshot() : base(StringComparer.OrdinalIgnoreCase) { }
    }

    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);

    private static Snapshot SnapshotFolder(string folder)
    {
        var snap = new Snapshot();
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(folder, file);
            var info = new FileInfo(file);
            long size = info.Length;
            DateTime time = info.LastWriteTimeUtc;
            string hash;
            using (var stream = OpenShared(file))
                hash = Convert.ToHexString(SHA256.HashData(stream));
            info.Refresh();
            if (info.Length != size || info.LastWriteTimeUtc != time)
                throw new IOException("The file changed while it was being read.");
            snap[rel] = new FileState(size, time, hash);
        }
        return snap;
    }

    private static bool SameContent(Snapshot a, Snapshot b)
    {
        if (a.Count != b.Count) return false;
        foreach (var pair in a)
            if (!b.TryGetValue(pair.Key, out var other) || other.Size != pair.Value.Size || other.Hash != pair.Value.Hash)
                return false;
        return true;
    }

    private static bool SameSnapshot(Snapshot a, Snapshot b)
    {
        if (!SameContent(a, b)) return false;
        foreach (var pair in a)
            if (b[pair.Key].WriteUtc != pair.Value.WriteUtc) return false;
        return true;
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using (var input = OpenShared(file))
            using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                input.CopyTo(output);
            File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(file));
        }
    }

    private static string CopyProfile(string? profilePath, string partial)
    {
        if (profilePath == null || !File.Exists(profilePath))
            return "profile8.lsf was not found";
        string dest = Path.Combine(partial, ProfileFileName);
        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                var info = new FileInfo(profilePath);
                long size = info.Length;
                DateTime time = info.LastWriteTimeUtc;
                string before;
                using (var s = OpenShared(profilePath)) before = Convert.ToHexString(SHA256.HashData(s));
                if (File.Exists(dest)) File.Delete(dest);
                using (var input = OpenShared(profilePath))
                using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    input.CopyTo(output);
                string copied;
                using (var s = File.OpenRead(dest)) copied = Convert.ToHexString(SHA256.HashData(s));
                info.Refresh();
                string after;
                using (var s = OpenShared(profilePath)) after = Convert.ToHexString(SHA256.HashData(s));
                if (before == copied && before == after && info.Length == size && info.LastWriteTimeUtc == time)
                    return "";
            }
            catch (Exception ex)
            {
                if (attempt == Attempts) return "profile8.lsf could not be copied (" + ReasonFor(ex) + ")";
            }
            Thread.Sleep(300);
        }
        try { if (File.Exists(dest)) File.Delete(dest); } catch { }
        return "profile8.lsf changed while it was being copied";
    }

    private static string MovePartialToDatedFolder(string backupRoot, string partial)
    {
        string stamp = DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture);
        for (int extra = 1; ; extra++)
        {
            string name = extra == 1 ? stamp : $"{stamp} ({extra})";
            string folder = Path.Combine(backupRoot, name);
            if (Directory.Exists(folder) || File.Exists(folder)) continue;
            try
            {
                Directory.Move(partial, folder);
                return folder;
            }
            catch (IOException) when (Directory.Exists(folder))
            {
                // Another copy took the name first; try the next one. Never replace it.
            }
        }
    }

    private sealed class BackupRecord
    {
        public string RunFolderName { get; set; } = "";
        public bool Verified { get; set; }
        public Dictionary<string, string> Files { get; set; } = new();
        public Dictionary<string, long> Sizes { get; set; } = new();
    }

    private static void WriteRecord(string runBackupFolder, string runName, Snapshot files)
    {
        var record = new BackupRecord { RunFolderName = runName, Verified = true };
        foreach (var f in files)
        {
            record.Files[f.Key] = f.Value.Hash;
            record.Sizes[f.Key] = f.Value.Size;
        }
        string path = RecordPath(runBackupFolder);
        File.WriteAllText(path, JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>The record sits beside the copied run folder, so the run folder holds only the game's own files.</summary>
    private static string RecordPath(string runBackupFolder) =>
        runBackupFolder.TrimEnd(Path.DirectorySeparatorChar) + RecordSuffix;

    /// <summary>The newest backup of this run whose copy still matches its recorded SHA-256 values.</summary>
    private static (string Folder, Snapshot Files)? LatestVerifiedBackup(string backupRoot, string runName, string sessionId)
    {
        var found = HonourBackupRetention.Find(backupRoot, runName, sessionId, IsVerifiedCopy);
        foreach (var entry in found.Verified)
        {
            try
            {
                return (entry.DatedFolder, SnapshotFolder(Path.Combine(entry.DatedFolder, runName)));
            }
            catch { }
        }
        return null;
    }

    /// <summary>True when the copied run folder still holds exactly the files and SHA-256 values in its record.</summary>
    private static bool IsVerifiedCopy(string runFolder, string recordPath)
    {
        try
        {
            var record = JsonSerializer.Deserialize<BackupRecord>(File.ReadAllText(recordPath));
            if (record == null || !record.Verified) return false;
            var actual = SnapshotFolder(runFolder);
            if (actual.Count != record.Files.Count) return false;
            return record.Files.All(f => actual.TryGetValue(f.Key, out var a) && a.Hash == f.Value);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Removes only a partial folder this scan created itself.</summary>
    private static void DeleteOwnPartial(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
        }
        Directory.Delete(path, recursive: true);
    }

    private static bool IsDiskFull(Exception ex) =>
        ex is IOException && ((ex.HResult & 0xFFFF) == 0x70 || (ex.HResult & 0xFFFF) == 0x27 || (ex.HResult & 0xFFFF) == 28);

    private static string ReasonFor(Exception ex)
    {
        if (IsDiskFull(ex)) return "the disk is full";
        if (ex is UnauthorizedAccessException) return "access was denied";
        if (ex is IOException io)
        {
            int code = io.HResult & 0xFFFF;
            if (code == 0x20 || code == 0x21) return "the file is in use by another program";
            if (io.Message.Contains("changed while", StringComparison.Ordinal)) return "the game was saving at that moment";
            return "a file could not be read or written";
        }
        return Short(ex);
    }

    private static string Short(Exception ex) => ex.GetType().Name;
}
