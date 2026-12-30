using System.Globalization;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;

namespace Bg3Editor.Core;

/// <summary>
/// Keeps at most <see cref="HonourBackupRetention.KeepPerRun"/> verified backups of each Honour run,
/// grouped in a folder named after the character and a short piece of the run's session GUID.
/// Old backups are moved to the Recycle Bin (the desktop Trash on other systems), never deleted permanently.
/// </summary>
internal static class HonourBackupRetention
{
    public const int KeepPerRun = 10;
    private const string RecordSuffix = ".backup-record.json";

    internal sealed class RunBackups
    {
        public required string RunFolderName { get; init; }
        public required string SessionId { get; init; }
        /// <summary>The run's own folder under the backup root, or null when it has none yet.</summary>
        public string? GroupFolder { get; set; }
        /// <summary>Verified backups, newest first.</summary>
        public List<BackupEntry> Verified { get; } = new();
        public List<BackupEntry> Damaged { get; } = new();
    }

    internal sealed class BackupEntry
    {
        public required string DatedFolder { get; init; }
        public required string DatedName { get; init; }
        /// <summary>True for the first layout, where dated folders sat directly in the backup root.</summary>
        public bool OldLayout { get; init; }
        /// <summary>How many runs this dated folder holds.</summary>
        public int RunsInFolder { get; init; }
    }

    public sealed class PruneResult
    {
        public int Moved { get; set; }
        public int LeftInPlace { get; set; }
        public int SkippedShared { get; set; }
    }

    /// <summary>Test hook: replaces the Recycle Bin / Trash move. Returns true when the folder was moved away.</summary>
    internal static Func<string, bool>? RecycleOverrideForTests;

    public static bool IsLink(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (info.LinkTarget != null) return true;
            return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch { return true; }
    }

    private static bool IsLinkFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.LinkTarget != null || (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0);
        }
        catch { return true; }
    }

    private static bool IsInside(string root, string path)
    {
        string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string p = Path.GetFullPath(path);
        return p.StartsWith(r, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        string[] dirs;
        try { dirs = Directory.GetDirectories(folder); } catch { return Array.Empty<string>(); }
        return dirs.Where(d => !IsLink(d));
    }

    /// <summary>Finds the backups of one run, in the grouped layout and in the earlier flat layout.</summary>
    public static RunBackups Find(string backupRoot, string runFolderName, string sessionId, Func<string, string, bool> isVerified)
    {
        var result = new RunBackups { RunFolderName = runFolderName, SessionId = sessionId };
        if (!Directory.Exists(backupRoot) || IsLink(backupRoot)) return result;

        foreach (var d in SafeDirectories(backupRoot))
        {
            string name = Path.GetFileName(d);
            if (HonourSaveBackup.IsDatedName(name))
            {
                var entry = EntryFor(d, runFolderName, oldLayout: true, isVerified, out bool verified);
                if (entry == null) continue;
                (verified ? result.Verified : result.Damaged).Add(entry);
                continue;
            }
            if (name.StartsWith(".", StringComparison.Ordinal)) continue;

            bool holdsRun = false;
            foreach (var dated in SafeDirectories(d))
            {
                if (!HonourSaveBackup.IsDatedName(Path.GetFileName(dated))) continue;
                var entry = EntryFor(dated, runFolderName, oldLayout: false, isVerified, out bool verified);
                if (entry == null) continue;
                holdsRun = true;
                (verified ? result.Verified : result.Damaged).Add(entry);
            }
            // The run's folder is the one that holds its backups, or an empty folder ending in its short GUID.
            if (result.GroupFolder == null && (holdsRun || OwnsEmptyGroup(d, sessionId)))
                result.GroupFolder = d;
        }

        result.Verified.Sort((a, b) => CompareDated(b.DatedName, a.DatedName));
        result.Damaged.Sort((a, b) => CompareDated(b.DatedName, a.DatedName));
        return result;
    }

    private static bool OwnsEmptyGroup(string folder, string sessionId)
    {
        string name = Path.GetFileName(folder);
        string shortId = ShortId(sessionId);
        bool named = name.EndsWith(" - " + shortId, StringComparison.OrdinalIgnoreCase)
            || name.Equals(sessionId, StringComparison.OrdinalIgnoreCase);
        if (!named) return false;
        try { return !Directory.EnumerateFileSystemEntries(folder).Any(); } catch { return false; }
    }

    public static string ShortId(string sessionId) => sessionId.Length >= 8 ? sessionId.Substring(0, 8).ToLowerInvariant() : sessionId;

    /// <summary>Sorts "yyyy-MM-dd HHmmss" and "yyyy-MM-dd HHmmss (2)" in creation order.</summary>
    private static int CompareDated(string a, string b)
    {
        string sa = a.Length >= 17 ? a.Substring(0, 17) : a;
        string sb = b.Length >= 17 ? b.Substring(0, 17) : b;
        int c = string.CompareOrdinal(sa, sb);
        if (c != 0) return c;
        return Suffix(a).CompareTo(Suffix(b));

        static int Suffix(string s)
        {
            int open = s.IndexOf('(');
            if (open < 0) return 1;
            int close = s.IndexOf(')', open);
            return close > open && int.TryParse(s.AsSpan(open + 1, close - open - 1), out int n) ? n : 1;
        }
    }

    private static BackupEntry? EntryFor(string dated, string runFolderName, bool oldLayout, Func<string, string, bool> isVerified, out bool verified)
    {
        verified = false;
        string runFolder = Path.Combine(dated, runFolderName);
        string record = runFolder + RecordSuffix;
        if (!Directory.Exists(runFolder) || IsLink(runFolder)) return null;
        if (!File.Exists(record) || IsLinkFile(record)) return null;
        int runs = 0;
        foreach (var sub in SafeDirectories(dated))
            if (File.Exists(sub + RecordSuffix)) runs++;
        verified = isVerified(runFolder, record);
        return new BackupEntry { DatedFolder = dated, DatedName = Path.GetFileName(dated), OldLayout = oldLayout, RunsInFolder = runs };
    }

    /// <summary>The folder that will hold this run's backups, created if needed.</summary>
    public static string GroupFolderFor(string backupRoot, RunBackups run, string? characterName)
    {
        if (run.GroupFolder != null) return run.GroupFolder;
        string baseName = GroupName(characterName, run.SessionId);
        string folder = Path.Combine(backupRoot, baseName);
        for (int extra = 2; Directory.Exists(folder) || File.Exists(folder); extra++)
        {
            // A folder with this name exists but does not belong to this run; do not mix them.
            folder = Path.Combine(backupRoot, baseName + " (" + extra + ")");
        }
        Directory.CreateDirectory(folder);
        run.GroupFolder = folder;
        return folder;
    }

    public static string GroupName(string? characterName, string sessionId)
    {
        string safe = Sanitize(characterName);
        return safe.Length == 0 ? sessionId : safe + " - " + ShortId(sessionId);
    }

    public static string Sanitize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }).ToHashSet();
        var sb = new StringBuilder();
        foreach (char c in name.Trim())
            sb.Append(invalid.Contains(c) || char.IsControl(c) ? '_' : c);
        string s = sb.ToString().Trim().Trim('.', ' ');
        if (s.Length > 40) s = s.Substring(0, 40).Trim();
        string[] reserved = ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "LPT1", "LPT2", "LPT3"];
        if (reserved.Contains(s.ToUpperInvariant())) s = "_" + s;
        return s;
    }

    /// <summary>
    /// After a new verified backup, moves this run's oldest verified backups to the Recycle Bin
    /// until at most <see cref="KeepPerRun"/> verified backups remain. Damaged copies are left alone and not counted.
    /// </summary>
    public static PruneResult Prune(string backupRoot, RunBackups run)
    {
        var result = new PruneResult();
        var verified = run.Verified.OrderByDescending(e => e, Comparer<BackupEntry>.Create((a, b) => CompareDated(a.DatedName, b.DatedName))).ToList();
        int extra = verified.Count - KeepPerRun;
        if (extra <= 0) return result;
        // Oldest first.
        foreach (var entry in verified.AsEnumerable().Reverse())
        {
            if (extra <= 0) break;
            if (entry.RunsInFolder > 1)
            {
                // An earlier backup folder shared by two runs is left alone so the other run keeps its copy.
                result.SkippedShared++;
                continue;
            }
            if (!IsOwnDatedFolder(backupRoot, entry, run.RunFolderName)) continue;
            if (Recycle(entry.DatedFolder))
            {
                result.Moved++;
                extra--;
            }
            else
            {
                // Leave it, and do not move a newer backup in its place.
                result.LeftInPlace++;
                break;
            }
        }
        return result;
    }

    /// <summary>True only for a dated folder this feature made, inside the Honour backup folder, holding only this run.</summary>
    private static bool IsOwnDatedFolder(string backupRoot, BackupEntry entry, string runFolderName)
    {
        string dated = entry.DatedFolder;
        if (!Directory.Exists(dated) || IsLink(dated) || !IsInside(backupRoot, dated)) return false;
        if (!HonourSaveBackup.IsDatedName(Path.GetFileName(dated))) return false;
        string? parent = Path.GetDirectoryName(Path.GetFullPath(dated));
        if (parent == null || IsLink(parent)) return false;
        if (!entry.OldLayout && IsLink(parent)) return false;

        string runFolder = Path.Combine(dated, runFolderName);
        string record = runFolder + RecordSuffix;
        if (!Directory.Exists(runFolder) || IsLink(runFolder) || !File.Exists(record) || IsLinkFile(record)) return false;

        // Only the expected contents: this run's folder, its record, and profile8.lsf. Anything else was put there by someone.
        foreach (var item in Directory.GetFileSystemEntries(dated))
        {
            string n = Path.GetFileName(item);
            bool expected = n.Equals(runFolderName, StringComparison.OrdinalIgnoreCase)
                || n.Equals(runFolderName + RecordSuffix, StringComparison.OrdinalIgnoreCase)
                || n.Equals(HonourSaveBackup.ProfileFileName, StringComparison.OrdinalIgnoreCase);
            if (!expected) return false;
            if (IsLinkFile(item) && !Directory.Exists(item)) return false;
            if (Directory.Exists(item) && IsLink(item)) return false;
        }
        // No links anywhere inside the run folder.
        foreach (var item in Directory.GetFileSystemEntries(runFolder, "*", SearchOption.AllDirectories))
        {
            if (new FileInfo(item).LinkTarget != null) return false;
        }
        return true;
    }

    public static bool Recycle(string folder)
    {
        try
        {
            if (RecycleOverrideForTests != null) return RecycleOverrideForTests(folder) && !Directory.Exists(folder);
            bool ok = OperatingSystem.IsWindows() ? RecycleWindows(folder) : TrashFreedesktop(folder);
            return ok && !Directory.Exists(folder);
        }
        catch
        {
            return false;
        }
    }

    private static bool RecycleWindows(string folder)
    {
        var op = new SHFILEOPSTRUCT
        {
            wFunc = 3, // FO_DELETE
            pFrom = Path.GetFullPath(folder) + "\0\0",
            fFlags = 0x0040 | 0x0010 | 0x0004 | 0x0400 // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI
        };
        int result = SHFileOperation(ref op);
        return result == 0 && !op.fAnyOperationsAborted;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    /// <summary>Moves the folder to the desktop Trash (freedesktop.org Trash specification), on the same drive.</summary>
    private static bool TrashFreedesktop(string folder)
    {
        string full = Path.GetFullPath(folder);
        string dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME") ?? "";
        if (string.IsNullOrWhiteSpace(dataHome))
            dataHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        string trash = Path.Combine(dataHome, "Trash");
        string files = Path.Combine(trash, "files");
        string info = Path.Combine(trash, "info");
        Directory.CreateDirectory(files);
        Directory.CreateDirectory(info);

        string name = Path.GetFileName(full);
        string target = name;
        for (int i = 1; File.Exists(Path.Combine(files, target)) || Directory.Exists(Path.Combine(files, target)) || File.Exists(Path.Combine(info, target + ".trashinfo")); i++)
            target = name + "." + i;
        string infoPath = Path.Combine(info, target + ".trashinfo");
        string escaped = string.Join("/", full.Split('/').Select(part => Uri.EscapeDataString(part)));
        using (var stream = new FileStream(infoPath, FileMode.CreateNew, FileAccess.Write))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            writer.Write("[Trash Info]\nPath=" + escaped + "\nDeletionDate=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "\n");
        try
        {
            Directory.Move(full, Path.Combine(files, target));
            return true;
        }
        catch (IOException)
        {
            // The Trash is on another drive: copy it there, check the copy, and only then remove the original folder.
            string dest = Path.Combine(files, target);
            try
            {
                CopyTree(full, dest);
                if (!SameTree(full, dest)) throw new IOException("The Trash copy did not match.");
                DeleteTree(full);
                return true;
            }
            catch
            {
                try { if (Directory.Exists(dest)) DeleteTree(dest); } catch { }
                try { File.Delete(infoPath); } catch { }
                return false;
            }
        }
        catch
        {
            try { File.Delete(infoPath); } catch { }
            return false;
        }
    }

    private static void CopyTree(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            if (new DirectoryInfo(dir).LinkTarget != null) throw new IOException("link");
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(source, dir)));
        }
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            if (new FileInfo(file).LinkTarget != null) throw new IOException("link");
            File.Copy(file, Path.Combine(dest, Path.GetRelativePath(source, file)), overwrite: false);
        }
    }

    private static Dictionary<string, string> TreeHashes(string root)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            using var s = File.OpenRead(file);
            map[Path.GetRelativePath(root, file)] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s));
        }
        return map;
    }

    private static bool SameTree(string a, string b)
    {
        var x = TreeHashes(a);
        var y = TreeHashes(b);
        return x.Count == y.Count && x.All(p => y.TryGetValue(p.Key, out var h) && h == p.Value);
    }

    private static void DeleteTree(string path)
    {
        foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
        }
        Directory.Delete(path, recursive: true);
    }
}
