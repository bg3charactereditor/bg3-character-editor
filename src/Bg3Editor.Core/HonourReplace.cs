using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Bg3Editor.Core;

public enum HonourReplaceOutcome
{
    Replaced,
    Restored,
    Refused,
    FailedOriginalIntact,
    FailedOriginalRestored,
    FailedOriginalNotVerified
}

public sealed class HonourReplaceResult
{
    public required HonourReplaceOutcome Outcome { get; init; }
    public required string Message { get; init; }
    /// <summary>The dated Honour backup folder holding the save as it was before this action.</summary>
    public string? BackupFolder { get; init; }
    public string? NewHash { get; init; }
    public ExportResult? Export { get; init; }
    public bool Changed => Outcome is HonourReplaceOutcome.Replaced or HonourReplaceOutcome.Restored;
}

public sealed class HonourBackupChoice
{
    public required string DatedFolder { get; init; }
    public required string Label { get; init; }
    public required string SaveHash { get; init; }
}

/// <summary>What the editor recorded about an Honour save when it opened it.</summary>
public sealed class HonourOpenState
{
    public required string LsvPath { get; init; }
    public required string RunFolder { get; init; }
    public required string RunFolderName { get; init; }
    public required string SessionId { get; init; }
    public required string StoryFolder { get; init; }
    /// <summary>SHA-256 of every file in the run folder when the save was opened.</summary>
    public required Dictionary<string, string> FolderHashes { get; init; }
    public string SaveHash => FolderHashes.TryGetValue(HonourSaveBackup.SaveFileName, out var h) ? h : "";
}

/// <summary>
/// Replaces the one Honour Mode save with an edited version, or puts a backup back.
/// Only HonourMode.lsv is ever replaced. HonourMode.WebP and profile8.lsf are never written.
/// Every refusal and every failure leaves the save on disk as it was, and says so.
/// </summary>
public static class HonourReplace
{
    private static readonly Regex RunFolderPattern = new(
        @"^(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})__HonourMode$",
        RegexOptions.CultureInvariant);

    public const string GameRunningText =
        "Baldur's Gate 3 is running. Honour Mode saves automatically when you quit or return to the main menu, so close the game completely before you replace the save. Nothing was changed.";
    public const string ChangedText =
        "This Honour save changed on disk since the editor opened it (for example, the game saved when it closed). Nothing was changed. Open the save again to see the current version, then make your changes.";
    public const string LockedText =
        "The Honour save is in use by another program, most likely the game as it closes. Nothing was changed. Close Baldur's Gate 3 completely and try again.";
    public const string FailedRunText =
        "profile8.lsf lists this Honour run as a failed run, so the game will not continue it. Nothing was changed.";

    /// <summary>Test hooks.</summary>
    internal static Func<bool>? GameRunningOverrideForTests;
    internal static Action<string>? DuringBackupForTests;
    internal static Action<string>? BeforeSwapForTests;
    internal static Func<string, string, bool>? SwapOverrideForTests;
    internal static Action<string>? AfterSwapForTests;

    // ---------- recognition ----------

    /// <summary>
    /// True only for a real single-save Honour run in a Story folder: folder "&lt;GUID&gt;__HonourMode",
    /// file HonourMode.lsv, and the is58 meta check (SaveGameType 3, GameSessionID matching the folder).
    /// </summary>
    public static HonourOpenState? Recognize(string lsvPath)
    {
        try
        {
            string full = Path.GetFullPath(SavePaths.ResolveLsv(lsvPath));
            if (!Path.GetFileName(full).Equals(HonourSaveBackup.SaveFileName, StringComparison.OrdinalIgnoreCase)) return null;
            string runFolder = Path.GetDirectoryName(full)!;
            string runName = Path.GetFileName(runFolder);
            var m = RunFolderPattern.Match(runName);
            if (!m.Success) return null;
            string? story = Path.GetDirectoryName(runFolder);
            if (story == null || !Path.GetFileName(story.TrimEnd(Path.DirectorySeparatorChar)).Equals("Story", StringComparison.OrdinalIgnoreCase)) return null;
            if (!HonourSaveBackup.IsConfirmedHonourRun(full, m.Groups["id"].Value)) return null;
            var hashes = HashFolder(runFolder);
            return new HonourOpenState
            {
                LsvPath = full,
                RunFolder = runFolder,
                RunFolderName = runName,
                SessionId = m.Groups["id"].Value,
                StoryFolder = story,
                FolderHashes = hashes
            };
        }
        catch
        {
            return null;
        }
    }

    // ---------- game detection ----------

    public static bool IsGameRunning()
    {
        if (GameRunningOverrideForTests != null) return GameRunningOverrideForTests();
        foreach (var name in new[] { "bg3", "bg3_dx11" })
        {
            try
            {
                var list = Process.GetProcessesByName(name);
                bool any = list.Length > 0;
                foreach (var p in list) p.Dispose();
                if (any) return true;
            }
            catch
            {
                // If the process list cannot be read, fall through; the lock and hash checks still apply.
            }
        }
        return false;
    }

    // ---------- replace ----------

    public static HonourReplaceResult Replace(HonourOpenState opened, SaveEditRequest edits, string? backupRoot = null, string? profilePath = null, IProgress<string>? progress = null)
    {
        backupRoot ??= HonourSaveBackup.DefaultBackupRoot();
        profilePath ??= HonourSaveBackup.FindProfile(opened.StoryFolder);

        var pre = PreChecks(opened, profilePath);
        if (pre != null) return pre;

        progress?.Report("Backing up the Honour save and profile8.lsf.");
        string? backupFolder;
        try
        {
            backupFolder = MakeVerifiedBackup(opened, backupRoot, profilePath, out string why);
            if (backupFolder == null) return Refused("The backup could not be made (" + why + "). Nothing was changed.");
        }
        catch (Exception ex)
        {
            return Refused("The backup could not be made (" + Reason(ex) + "). Nothing was changed.");
        }
        DuringBackupForTests?.Invoke(opened.RunFolder);

        // The game may have saved while the backup was made.
        pre = PreChecks(opened, profilePath);
        if (pre != null) return WithBackup(pre, backupFolder);

        progress?.Report("Writing and checking the edited save.");
        string work = Path.Combine(opened.StoryFolder, ".bg3editor-replace-" + Guid.NewGuid().ToString("N"));
        string edited;
        ExportResult export;
        try
        {
            Directory.CreateDirectory(work);
            string destStory = Path.Combine(work, "Story");
            Directory.CreateDirectory(destStory);
            var request = CloneWithName(edits, "HonourMode");
            export = new SaveService().Export(opened.LsvPath, request, Path.Combine(work, "export-backup"), destStory, progress);
            edited = Path.Combine(export.NewSaveFolder, "HonourMode.lsv");
            if (!File.Exists(edited))
                return WithBackup(Failed(opened, "the edited save was not written where expected"), backupFolder);
            // Existing self-checks ran inside Export. Reopen it the way the editor opens a save.
            var reopened = new SaveService().Load(edited);
            if (!HonourSaveBackup.IsConfirmedHonourRun(edited, opened.SessionId))
                return WithBackup(Failed(opened, "the edited save no longer reads as this Honour run"), backupFolder);
            if (reopened.Characters.Count == 0)
                return WithBackup(Failed(opened, "the edited save could not be reopened with its characters"), backupFolder);
        }
        catch (Exception ex)
        {
            TryDeleteTree(work);
            var again = PreChecks(opened, profilePath);
            if (again != null) return WithBackup(again, backupFolder);
            return WithBackup(Failed(opened, "the edited save could not be written or checked (" + ex.Message + ")"), backupFolder);
        }

        try
        {
            return Swap(opened, edited, backupFolder, profilePath, export, restore: false, progress);
        }
        finally
        {
            TryDeleteTree(work);
        }
    }

    // ---------- restore ----------

    public static List<HonourBackupChoice> ListBackups(HonourOpenState opened, string? backupRoot = null)
    {
        backupRoot ??= HonourSaveBackup.DefaultBackupRoot();
        var list = new List<HonourBackupChoice>();
        var found = HonourBackupRetention.Find(backupRoot, opened.RunFolderName, opened.SessionId, IsVerifiedCopy);
        foreach (var e in found.Verified)
        {
            string lsv = Path.Combine(e.DatedFolder, opened.RunFolderName, HonourSaveBackup.SaveFileName);
            if (!File.Exists(lsv)) continue;
            string hash = HashFile(lsv);
            string when = e.DatedName;
            if (DateTime.TryParseExact(e.DatedName.Length >= 17 ? e.DatedName[..17] : e.DatedName, "yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                when = t.ToString("MMM d, yyyy h:mm:ss tt", CultureInfo.InvariantCulture) + (e.DatedName.Length > 17 ? e.DatedName[17..] : "");
            list.Add(new HonourBackupChoice { DatedFolder = e.DatedFolder, Label = when, SaveHash = hash });
        }
        return list;
    }

    public static HonourReplaceResult Restore(HonourOpenState opened, string backupDatedFolder, string? backupRoot = null, string? profilePath = null, IProgress<string>? progress = null)
    {
        backupRoot ??= HonourSaveBackup.DefaultBackupRoot();
        profilePath ??= HonourSaveBackup.FindProfile(opened.StoryFolder);

        var pre = PreChecks(opened, profilePath);
        if (pre != null) return pre;

        string source = Path.Combine(backupDatedFolder, opened.RunFolderName, HonourSaveBackup.SaveFileName);
        try
        {
            var found = HonourBackupRetention.Find(backupRoot, opened.RunFolderName, opened.SessionId, IsVerifiedCopy);
            bool known = found.Verified.Any(e => Path.GetFullPath(e.DatedFolder).TrimEnd(Path.DirectorySeparatorChar)
                .Equals(Path.GetFullPath(backupDatedFolder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase));
            if (!known || !File.Exists(source))
                return Refused("That backup could not be found or no longer matches its recorded SHA-256 check. Nothing was changed.");
            if (!HonourSaveBackup.IsConfirmedHonourRun(source, opened.SessionId))
                return Refused("That backup does not read as this Honour run. Nothing was changed.");
            new SaveService().Load(source);
        }
        catch (Exception ex)
        {
            return Refused("That backup could not be read (" + ex.Message + "). Nothing was changed.");
        }

        progress?.Report("Backing up the current Honour save and profile8.lsf.");
        string? backupFolder;
        try
        {
            backupFolder = MakeVerifiedBackup(opened, backupRoot, profilePath, out string why);
            if (backupFolder == null) return Refused("The backup could not be made (" + why + "). Nothing was changed.");
        }
        catch (Exception ex)
        {
            return Refused("The backup could not be made (" + Reason(ex) + "). Nothing was changed.");
        }
        DuringBackupForTests?.Invoke(opened.RunFolder);
        pre = PreChecks(opened, profilePath);
        if (pre != null) return WithBackup(pre, backupFolder);

        // Copy the backup's save to a private temp file so the backup itself is never moved.
        string work = Path.Combine(opened.StoryFolder, ".bg3editor-replace-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(work);
            string copy = Path.Combine(work, "HonourMode.lsv");
            File.Copy(source, copy, overwrite: false);
            if (HashFile(copy) != HashFile(source))
                return WithBackup(Failed(opened, "the backup copy could not be verified"), backupFolder);
            return Swap(opened, copy, backupFolder, profilePath, null, restore: true, progress);
        }
        catch (Exception ex)
        {
            return WithBackup(Failed(opened, "the backup could not be prepared (" + Reason(ex) + ")"), backupFolder);
        }
        finally
        {
            TryDeleteTree(work);
        }
    }

    // ---------- shared steps ----------

    private static HonourReplaceResult? PreChecks(HonourOpenState opened, string? profilePath)
    {
        if (IsGameRunning()) return Refused(GameRunningText);
        if (!File.Exists(opened.LsvPath)) return Refused("The Honour save is no longer in its folder. Nothing was changed.");
        if (IsLocked(opened.LsvPath)) return Refused(LockedText);
        Dictionary<string, string> now;
        try { now = HashFolder(opened.RunFolder); }
        catch (IOException) { return Refused(LockedText); }
        catch (UnauthorizedAccessException) { return Refused(LockedText); }
        if (!SameHashes(opened.FolderHashes, now)) return Refused(ChangedText);

        if (profilePath == null || !File.Exists(profilePath))
            return Refused("profile8.lsf could not be found, so the editor cannot check whether this run failed or back it up. Nothing was changed.");
        try
        {
            var sessions = HonourProfile.Read(profilePath);
            if (sessions.Sessions.Any(s => s.Equals(opened.SessionId, StringComparison.OrdinalIgnoreCase)))
                return Refused(FailedRunText);
        }
        catch (SaveFormatException ex) when (ex.Message.Contains("no DisabledSingleSaveSessions", StringComparison.Ordinal))
        {
            // No list means no failed run is recorded.
        }
        catch (Exception ex)
        {
            return Refused("profile8.lsf could not be read (" + Reason(ex) + "). Nothing was changed.");
        }
        return null;
    }

    private static string? MakeVerifiedBackup(HonourOpenState opened, string backupRoot, string? profilePath, out string why)
    {
        why = "";
        var report = HonourSaveBackup.Run(opened.StoryFolder, backupRoot, profilePath);
        var run = report.Runs.FirstOrDefault(r => r.RunFolderName.Equals(opened.RunFolderName, StringComparison.OrdinalIgnoreCase));
        if (run == null) { why = "this Honour run was not found by the backup"; return null; }
        if (run.Outcome == HonourBackupOutcome.CouldNotBackUp || run.BackupFolder == null)
        {
            why = string.IsNullOrWhiteSpace(run.Reason) ? "unknown error" : run.Reason;
            return null;
        }
        string folder = run.BackupFolder;
        string copyRun = Path.Combine(folder, opened.RunFolderName);
        // Full check: the copied folder must equal what the editor opened, by SHA-256.
        var copied = HashFolder(copyRun);
        if (!SameHashes(opened.FolderHashes, copied)) { why = "the backup does not match the save"; return null; }
        if (!IsVerifiedCopy(copyRun, copyRun + ".backup-record.json")) { why = "the backup did not pass its SHA-256 check"; return null; }
        string profileCopy = Path.Combine(folder, HonourSaveBackup.ProfileFileName);
        if (profilePath == null || !File.Exists(profileCopy)) { why = "profile8.lsf was not backed up"; return null; }
        if (HashFile(profileCopy) != HashFile(profilePath))
        {
            // The save was unchanged, so the earlier backup was reused, but profile8.lsf has changed since.
            // Keep a separate copy of the current profile8.lsf beside that backup, never overwriting one.
            string extra = Path.Combine(folder, "profile8 before replace " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + ".lsf");
            for (int n = 2; File.Exists(extra); n++) extra = Path.Combine(folder, "profile8 before replace " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + " (" + n + ").lsf");
            File.Copy(profilePath, extra, overwrite: false);
            if (HashFile(extra) != HashFile(profilePath)) { why = "profile8.lsf could not be backed up"; return null; }
        }
        if (!Directory.Exists(folder)) { why = "the backup folder is missing"; return null; }
        return folder;
    }

    private static HonourReplaceResult Swap(HonourOpenState opened, string newLsv, string backupFolder, string? profilePath,
        ExportResult? export, bool restore, IProgress<string>? progress)
    {
        string newHash = HashFile(newLsv);
        string temp = Path.Combine(opened.RunFolder, ".bg3editor-replace-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool swapped = false;
        try
        {
            using (var input = File.OpenRead(newLsv))
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(true);
            }
            if (HashFile(temp) != newHash)
                return WithBackup(Failed(opened, "the temporary copy did not match the edited save"), backupFolder);

            BeforeSwapForTests?.Invoke(opened.RunFolder);
            var pre = PreChecks(opened, profilePath);
            if (pre != null) return WithBackup(pre, backupFolder);
            if (!Directory.Exists(backupFolder) || !File.Exists(Path.Combine(backupFolder, opened.RunFolderName, HonourSaveBackup.SaveFileName)))
                return WithBackup(Refused("The backup made before the replace is missing. Nothing was changed."), backupFolder);

            progress?.Report(restore ? "Putting the backup back." : "Replacing the Honour save.");
            try
            {
                if (SwapOverrideForTests != null)
                {
                    if (!SwapOverrideForTests(temp, opened.LsvPath)) throw new IOException("simulated failure");
                }
                else
                {
                    File.Move(temp, opened.LsvPath, overwrite: true);
                }
                swapped = true;
            }
            catch (Exception ex)
            {
                swapped = File.Exists(opened.LsvPath) && HashFile(opened.LsvPath) == newHash;
                if (!swapped)
                {
                    var intact = VerifyOriginal(opened);
                    return WithBackup(intact, backupFolder, "The replace could not be done (" + Reason(ex) + "). ");
                }
            }

            AfterSwapForTests?.Invoke(opened.LsvPath);
            if (HashFile(opened.LsvPath) == newHash)
            {
                // Other files in the folder must be as they were.
                var now = HashFolder(opened.RunFolder);
                bool othersSame = opened.FolderHashes.Where(p => !p.Key.Equals(HonourSaveBackup.SaveFileName, StringComparison.OrdinalIgnoreCase))
                    .All(p => now.TryGetValue(p.Key, out var h) && h == p.Value)
                    && now.Keys.Count(k => !k.StartsWith(".bg3editor-replace-", StringComparison.Ordinal)) == opened.FolderHashes.Count;
                string message = restore
                    ? "Done. The backup was put back as your Honour Mode save and checked. The save it replaced was backed up first to " + backupFolder + "."
                    : "Done. Your Honour Mode save was replaced with the edited version and checked. The previous version was backed up first to " + backupFolder + ". You can keep editing and replace it again.";
                if (!othersSame) message += " Note: another file in the Honour save folder changed during the replace.";
                if (export != null && export.SkippedItems.Count > 0) message = RefusedItems.Summary(export) + " " + message;
                return new HonourReplaceResult
                {
                    Outcome = restore ? HonourReplaceOutcome.Restored : HonourReplaceOutcome.Replaced,
                    Message = message,
                    BackupFolder = backupFolder,
                    NewHash = newHash,
                    Export = export
                };
            }
            return WithBackup(PutBack(opened, backupFolder, "the replaced save did not match the checked copy"), backupFolder);
        }
        catch (Exception ex)
        {
            if (!swapped)
            {
                bool stillOld = false;
                try { stillOld = HashFile(opened.LsvPath) == opened.SaveHash; } catch { }
                if (stillOld) return WithBackup(Failed(opened, Reason(ex)), backupFolder);
            }
            return WithBackup(PutBack(opened, backupFolder, Reason(ex)), backupFolder);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private static HonourReplaceResult VerifyOriginal(HonourOpenState opened)
    {
        try
        {
            if (File.Exists(opened.LsvPath) && HashFile(opened.LsvPath) == opened.SaveHash && SameHashes(opened.FolderHashes, HashFolder(opened.RunFolder)))
                return Failed(opened, "");
        }
        catch { }
        return new HonourReplaceResult
        {
            Outcome = HonourReplaceOutcome.FailedOriginalNotVerified,
            Message = "The Honour save could not be confirmed unchanged. Check it before playing, or use Restore to put the backup back."
        };
    }

    private static HonourReplaceResult PutBack(HonourOpenState opened, string backupFolder, string why)
    {
        try
        {
            string backupLsv = Path.Combine(backupFolder, opened.RunFolderName, HonourSaveBackup.SaveFileName);
            string temp = Path.Combine(opened.RunFolder, ".bg3editor-replace-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.Copy(backupLsv, temp, overwrite: false);
            if (HashFile(temp) != opened.SaveHash) throw new IOException("backup mismatch");
            try { File.SetAttributes(opened.LsvPath, FileAttributes.Normal); } catch { }
            File.Move(temp, opened.LsvPath, overwrite: true);
            if (HashFile(opened.LsvPath) == opened.SaveHash)
                return new HonourReplaceResult
                {
                    Outcome = HonourReplaceOutcome.FailedOriginalRestored,
                    Message = "The replace did not finish correctly (" + why + "). The previous Honour save was put back from the backup and checked. The backup is in " + backupFolder + ".",
                    BackupFolder = backupFolder
                };
        }
        catch { }
        return new HonourReplaceResult
        {
            Outcome = HonourReplaceOutcome.FailedOriginalNotVerified,
            Message = "The replace did not finish correctly (" + why + "), and the previous Honour save could not be put back automatically. The backup is in " + backupFolder + ". Use Restore to put it back.",
            BackupFolder = backupFolder
        };
    }

    private static HonourReplaceResult Failed(HonourOpenState opened, string why) => new()
    {
        Outcome = HonourReplaceOutcome.FailedOriginalIntact,
        Message = "The Honour save was not replaced" + (why.Length > 0 ? " (" + why + ")" : "") + ". Your Honour save is unchanged; that was checked."
    };

    private static HonourReplaceResult Refused(string message) => new() { Outcome = HonourReplaceOutcome.Refused, Message = message };

    private static HonourReplaceResult WithBackup(HonourReplaceResult r, string backupFolder, string prefix = "") => new()
    {
        Outcome = r.Outcome,
        Message = prefix + r.Message,
        BackupFolder = backupFolder,
        NewHash = r.NewHash,
        Export = r.Export
    };

    private static SaveEditRequest CloneWithName(SaveEditRequest e, string name) => new()
    {
        Characters = e.Characters,
        Inspiration = e.Inspiration,
        Tadpoles = e.Tadpoles,
        HonourRuleset = e.HonourRuleset,
        Difficulty = e.Difficulty,
        PlayHours = e.PlayHours,
        PlayMinutes = e.PlayMinutes,
        SyncHeader = e.SyncHeader,
        GameFolder = e.GameFolder,
        NewSaveName = name
    };

    // ---------- helpers ----------

    internal static bool IsLocked(string path)
    {
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 0x20 or 0x21)
        {
            return true;
        }
        catch (IOException)
        {
            return OperatingSystem.IsWindows();
        }
    }

    private static Dictionary<string, string> HashFolder(string folder)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(folder, file);
            if (Path.GetFileName(file).StartsWith(".bg3editor-replace-", StringComparison.Ordinal)) continue;
            map[rel] = HashFile(file);
        }
        return map;
    }

    internal static string HashFile(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    private static bool SameHashes(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var h) && h == p.Value);

    private static bool IsVerifiedCopy(string runFolder, string recordPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(recordPath));
            if (!doc.RootElement.TryGetProperty("Verified", out var v) || !v.GetBoolean()) return false;
            var files = doc.RootElement.GetProperty("Files");
            var actual = HashFolder(runFolder);
            int count = 0;
            foreach (var f in files.EnumerateObject())
            {
                // A backup taken while a killed Replace or Restore had left a temp file in the run folder
                // also holds that file. It is not part of the save, so it is left out here as in HashFolder.
                if (Path.GetFileName(f.Name).StartsWith(".bg3editor-replace-", StringComparison.Ordinal)) continue;
                count++;
                if (!actual.TryGetValue(f.Name, out var h) || !h.Equals(f.Value.GetString(), StringComparison.OrdinalIgnoreCase)) return false;
            }
            return count == actual.Count;
        }
        catch { return false; }
    }

    private static void TryDeleteTree(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return;
            foreach (var f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
            Directory.Delete(path, true);
        }
        catch { }
    }

    private static string Reason(Exception ex)
    {
        if (ex is UnauthorizedAccessException) return "access was denied";
        if (ex is IOException io)
        {
            int code = io.HResult & 0xFFFF;
            if (code == 0x20 || code == 0x21) return "the file is in use by another program";
            if (code == 0x70 || code == 0x27) return "the disk is full";
        }
        return ex is SaveFormatException ? ex.Message : ex.GetType().Name;
    }
}
