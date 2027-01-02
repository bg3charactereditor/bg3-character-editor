using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>Automatic Honour Mode save backups made when the editor opens.</summary>
public class HonourBackupTests
{
    private static readonly string SampleLsv = SamplePath("BG3_TEST_HONOUR_SAMPLE", "honour-test/original/HonourMode.lsv");
    private static readonly string SampleProfile = SamplePath("BG3_TEST_HONOUR_PROFILE", "honour-test/original/profile8.lsf");
    private const string SampleId = "09cf2673-34ac-af74-3048-8fff251a6d13";
    private static readonly string OldHonour = SamplePath("BG3_TEST_OLD_HONOUR", "release-v1.2.0-work/stress/infolders/honour/honour.lsv");
    private const string OldId = "ed6fecd1-2779-5650-98b1-aed68b27fc10";
    private static readonly string NormalSave = SamplePath("BG3_TEST_NORMAL_SAVE", "release-v1.2.0-work/stress/infolders/tav-bv821/tav-bv821.lsv");

    /// <summary>Sample saves are not included in this repository. Point BG3_TEST_SAVES_ROOT at the folder that holds them.</summary>
    private static string SamplePath(string variable, string relative)
    {
        string? direct = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrWhiteSpace(direct)) return direct;
        string? root = Environment.GetEnvironmentVariable("BG3_TEST_SAVES_ROOT");
        return string.IsNullOrWhiteSpace(root) ? relative : Path.Combine(root, relative);
    }

    private sealed class Env : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "honour-backup-tests", Guid.NewGuid().ToString("N"));
        public string Profile => Path.Combine(Root, "PlayerProfiles", "Public");
        public string Story => Path.Combine(Profile, "Savegames", "Story");
        public string Backups => Path.Combine(Root, "backups", "Honour Mode Backups");
        public Env()
        {
            Directory.CreateDirectory(Story);
            if (File.Exists(SampleProfile)) File.Copy(SampleProfile, Path.Combine(Profile, "profile8.lsf"));
        }
        public string AddRun(string id, string? sourceLsv = null, string folderSuffix = "__HonourMode", string fileName = "HonourMode.lsv")
        {
            string folder = Path.Combine(Story, id + folderSuffix);
            Directory.CreateDirectory(folder);
            File.Copy(sourceLsv ?? SampleLsv, Path.Combine(folder, fileName));
            return folder;
        }
        public HonourBackupReport Run() => HonourSaveBackup.Run(Story, Backups);
        public void Dispose()
        {
            try
            {
                foreach (var f in Directory.GetFiles(Root, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(Root, true);
            }
            catch { }
        }
    }

    private static string Hash(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    private static Dictionary<string, (string Hash, DateTime Time, long Size)> State(string folder)
    {
        var map = new Dictionary<string, (string, DateTime, long)>();
        foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            map[Path.GetRelativePath(folder, f)] = (Hash(f), File.GetLastWriteTimeUtc(f), new FileInfo(f).Length);
        return map;
    }

    private static bool IsDated(string d) => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(d), @"^\d{4}-\d{2}-\d{2} \d{6}");

    private static void AssertUnchanged(Dictionary<string, (string Hash, DateTime Time, long Size)> before, string folder)
    {
        var after = State(folder);
        Assert.Equal(before.Count, after.Count);
        foreach (var p in before)
        {
            Assert.True(after.ContainsKey(p.Key), p.Key);
            Assert.Equal(p.Value.Hash, after[p.Key].Hash);
            Assert.Equal(p.Value.Time, after[p.Key].Time);
            Assert.Equal(p.Value.Size, after[p.Key].Size);
        }
    }

    private static string[] DatedFolders(string backups) =>
        Directory.Exists(backups)
            ? Directory.GetDirectories(backups).Where(d => !Path.GetFileName(d).StartsWith("."))
                .SelectMany(d => IsDated(d) ? new[] { d } : Directory.GetDirectories(d).Where(IsDated))
                .OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal).ToArray()
            : Array.Empty<string>();

    [Fact, Trait("Category", "Core")]
    public void RealSample_IsBackedUpByteForByte_WithProfile_AndOriginalUnchanged()
    {
        Assert.True(File.Exists(SampleLsv), "sample missing");
        using var env = new Env();
        string run = env.AddRun(SampleId);
        File.WriteAllBytes(Path.Combine(run, "HonourMode.WebP"), new byte[] { 1, 2, 3, 4 });
        var before = State(env.Profile);

        var report = env.Run();

        Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        Assert.Contains("backed up", report.Message);
        var dated = Assert.Single(DatedFolders(env.Backups));
        string copy = Path.Combine(dated, SampleId + "__HonourMode");
        Assert.Equal(Hash(Path.Combine(run, "HonourMode.lsv")), Hash(Path.Combine(copy, "HonourMode.lsv")));
        Assert.Equal(Hash(Path.Combine(run, "HonourMode.WebP")), Hash(Path.Combine(copy, "HonourMode.WebP")));
        Assert.Equal(2, Directory.GetFiles(copy).Length);
        Assert.True(File.Exists(Path.Combine(dated, "profile8.lsf")));
        Assert.Equal(Hash(SampleProfile), Hash(Path.Combine(dated, "profile8.lsf")));
        Assert.True(report.ProfileCopied);
        AssertUnchanged(before, env.Profile);
    }

    [Fact, Trait("Category", "Core")]
    public void UnchangedRun_IsSkipped_AndNoNewFolderIsMade()
    {
        using var env = new Env();
        env.AddRun(SampleId);
        Assert.Equal(HonourBackupOutcome.BackedUp, env.Run().Outcome);
        var first = DatedFolders(env.Backups);
        var report = env.Run();
        Assert.Equal(HonourBackupOutcome.AlreadyBackedUp, report.Outcome);
        Assert.Contains("already backed up", report.Message);
        Assert.Equal(first, DatedFolders(env.Backups));
    }

    [Fact, Trait("Category", "Core")]
    public void ChangedRun_GetsANewDatedBackup_AndTheOlderOneIsKept()
    {
        using var env = new Env();
        string run = env.AddRun(SampleId);
        env.Run();
        string old = Assert.Single(DatedFolders(env.Backups));
        string oldHash = Hash(Path.Combine(old, SampleId + "__HonourMode", "HonourMode.lsv"));
        File.AppendAllText(Path.Combine(run, "extra.txt"), "changed");
        Thread.Sleep(1100);
        var report = env.Run();
        Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        var all = DatedFolders(env.Backups);
        Assert.Equal(2, all.Length);
        Assert.True(Directory.Exists(old));
        Assert.Equal(oldHash, Hash(Path.Combine(old, SampleId + "__HonourMode", "HonourMode.lsv")));
    }

    [Fact, Trait("Category", "Core")]
    public void DamagedLatestBackup_IsNotTrusted_AndIsNotOverwritten()
    {
        using var env = new Env();
        env.AddRun(SampleId);
        env.Run();
        string first = Assert.Single(DatedFolders(env.Backups));
        File.WriteAllText(Path.Combine(first, SampleId + "__HonourMode", "HonourMode.lsv"), "damaged");
        Thread.Sleep(1100);
        var report = env.Run();
        Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        Assert.Equal(2, DatedFolders(env.Backups).Length);
        Assert.Equal("damaged", File.ReadAllText(Path.Combine(first, SampleId + "__HonourMode", "HonourMode.lsv")));
    }

    [Fact, Trait("Category", "Core")]
    public void NormalSave_AndEditedCopy_AreNotTreatedAsHonourRuns()
    {
        using var env = new Env();
        // A normal save, even if it were given the Honour ruleset, lives in a folder without the __HonourMode name.
        string normal = Path.Combine(env.Story, "Tav - Blighted Village");
        Directory.CreateDirectory(normal);
        if (File.Exists(NormalSave)) File.Copy(NormalSave, Path.Combine(normal, "Tav - Blighted Village.lsv"));
        // An edited copy the editor wrote from an Honour save.
        string edited = Path.Combine(env.Story, SampleId + "__HonourMode - Edited 1");
        Directory.CreateDirectory(edited);
        File.Copy(SampleLsv, Path.Combine(edited, "HonourMode - Edited 1.lsv"));
        // A folder named like an Honour run but holding a normal save (SaveGameType is not 3).
        if (File.Exists(NormalSave)) env.AddRun("11111111-2222-3333-4444-555555555555", NormalSave);

        var report = env.Run();
        Assert.Equal(HonourBackupOutcome.NoHonourSaves, report.Outcome);
        Assert.Empty(DatedFolders(env.Backups));
    }

    [Fact, Trait("Category", "Core")]
    public void MissingSavesFolder_IsReported_WithoutCreatingAnything()
    {
        using var env = new Env();
        var report = HonourSaveBackup.Run(Path.Combine(env.Root, "does-not-exist"), env.Backups);
        Assert.Equal(HonourBackupOutcome.SavesFolderMissing, report.Outcome);
        Assert.Contains("not found", report.Message);
        Assert.False(Directory.Exists(env.Backups));
    }

    [Fact, Trait("Category", "Core")]
    public void SeveralRuns_AreAllBackedUp_AndLaterOnlyTheChangedOne()
    {
        using var env = new Env();
        string a = env.AddRun(SampleId);
        string b = env.AddRun(OldId, OldHonour);
        var report = env.Run();
        Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        Assert.Equal(2, report.Runs.Count(r => r.Outcome == HonourBackupOutcome.BackedUp));
        Assert.Equal(2, DatedFolders(env.Backups).Length);
        Assert.Equal(2, Directory.GetDirectories(env.Backups).Length);
        string firstSample = Assert.Single(DatedFolders(env.Backups), d => Directory.Exists(Path.Combine(d, SampleId + "__HonourMode")));
        string first = Assert.Single(DatedFolders(env.Backups), d => Directory.Exists(Path.Combine(d, OldId + "__HonourMode")));
        Assert.True(File.Exists(Path.Combine(firstSample, SampleId + "__HonourMode", "HonourMode.lsv")));
        Assert.True(File.Exists(Path.Combine(first, OldId + "__HonourMode", "HonourMode.lsv")));

        Thread.Sleep(1100);
        File.WriteAllBytes(Path.Combine(b, "note.txt"), new byte[] { 9 });
        var second = env.Run();
        Assert.Equal(HonourBackupOutcome.BackedUp, second.Outcome);
        Assert.Single(second.Runs, r => r.Outcome == HonourBackupOutcome.BackedUp && r.RunFolderName.StartsWith(OldId));
        Assert.Single(second.Runs, r => r.Outcome == HonourBackupOutcome.AlreadyBackedUp && r.RunFolderName.StartsWith(SampleId));
        var all = DatedFolders(env.Backups);
        Assert.Equal(3, all.Length);
        string newest = all.Single(d => d != first && d != firstSample);
        Assert.False(Directory.Exists(Path.Combine(newest, SampleId + "__HonourMode")));
        Assert.True(File.Exists(Path.Combine(newest, OldId + "__HonourMode", "note.txt")));
        Assert.True(Directory.Exists(a));
    }

    [Fact, Trait("Category", "Core")]
    public void FolderWhoseSessionIdDoesNotMatch_IsNotBackedUp()
    {
        using var env = new Env();
        env.AddRun("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var report = env.Run();
        Assert.Equal(HonourBackupOutcome.NoHonourSaves, report.Outcome);
        Assert.Empty(DatedFolders(env.Backups));
    }

    [Fact, Trait("Category", "Core")]
    public void SaveChangedDuringCopy_IsRetried_AndNeverKeptAsAFinishedBackup()
    {
        using var env = new Env();
        string run = env.AddRun(SampleId);
        int calls = 0;
        var report = HonourSaveBackup.Run(env.Story, env.Backups, null, folder =>
        {
            calls++;
            File.AppendAllText(Path.Combine(folder, "HonourMode.lsv"), "x");
        });
        Assert.Equal(HonourBackupOutcome.CouldNotBackUp, report.Outcome);
        Assert.Contains("could not back up", report.Message);
        Assert.Contains("saving", report.Message);
        Assert.True(calls >= 2, "should retry");
        Assert.Empty(DatedFolders(env.Backups));
        Assert.Empty(Directory.Exists(env.Backups) ? Directory.GetFileSystemEntries(env.Backups) : Array.Empty<string>());
        Assert.True(Directory.Exists(run));
    }

    [Fact, Trait("Category", "Core")]
    public void SaveChangedOnceDuringCopy_SucceedsOnRetry()
    {
        using var env = new Env();
        env.AddRun(SampleId);
        int calls = 0;
        var report = HonourSaveBackup.Run(env.Story, env.Backups, null, folder =>
        {
            calls++;
            if (calls == 1) File.AppendAllText(Path.Combine(folder, "HonourMode.lsv"), "x");
        });
        Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        Assert.Equal(2, calls);
        Assert.Single(DatedFolders(env.Backups));
    }

    [Fact, Trait("Category", "Core")]
    public void ReadOnlyFiles_AreCopied_AndLeftReadOnly()
    {
        using var env = new Env();
        string run = env.AddRun(SampleId);
        string lsv = Path.Combine(run, "HonourMode.lsv");
        File.SetAttributes(lsv, FileAttributes.ReadOnly);
        try
        {
            var report = env.Run();
            Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
            Assert.True(File.GetAttributes(lsv).HasFlag(FileAttributes.ReadOnly));
            string copy = Path.Combine(DatedFolders(env.Backups)[0], SampleId + "__HonourMode", "HonourMode.lsv");
            Assert.Equal(Hash(lsv), Hash(copy));
        }
        finally
        {
            File.SetAttributes(lsv, FileAttributes.Normal);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void UnreadableSave_IsReported_AndDoesNotThrow()
    {
        if (Environment.UserName == "root") return;
        using var env = new Env();
        string run = env.AddRun(SampleId);
        string lsv = Path.Combine(run, "HonourMode.lsv");
        File.SetUnixFileMode(lsv, UnixFileMode.None);
        try
        {
            var report = env.Run();
            Assert.Equal(HonourBackupOutcome.CouldNotBackUp, report.Outcome);
            Assert.Contains("could not back up", report.Message);
            Assert.Empty(DatedFolders(env.Backups));
        }
        finally
        {
            File.SetUnixFileMode(lsv, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void BackupFolderNotWritable_IsReported_AndDoesNotThrow()
    {
        if (Environment.UserName == "root") return;
        using var env = new Env();
        env.AddRun(SampleId);
        string parent = Path.GetDirectoryName(env.Backups)!;
        Directory.CreateDirectory(parent);
        File.SetUnixFileMode(parent, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var report = env.Run();
            Assert.Equal(HonourBackupOutcome.CouldNotBackUp, report.Outcome);
            Assert.Contains("could not back up", report.Message);
        }
        finally
        {
            File.SetUnixFileMode(parent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void MissingProfile_StillBacksUpTheSave()
    {
        using var env = new Env();
        env.AddRun(SampleId);
        File.Delete(Path.Combine(env.Profile, "profile8.lsf"));
        var report = HonourSaveBackup.Run(env.Story, env.Backups, Path.Combine(env.Root, "no-profile.lsf"));
        Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        Assert.False(report.ProfileCopied);
        Assert.False(File.Exists(Path.Combine(DatedFolders(env.Backups)[0], "profile8.lsf")));
    }

    [Fact, Trait("Category", "Core")]
    public void OriginalCanStillBeOpenedForReadingAndWriting_AfterBackup()
    {
        using var env = new Env();
        string run = env.AddRun(SampleId);
        env.Run();
        string lsv = Path.Combine(run, "HonourMode.lsv");
        using var writer = new FileStream(lsv, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        Assert.True(writer.CanRead);
        var loaded = new SaveService();
        Assert.NotNull(loaded);
    }

    [Fact, Trait("Category", "Core")]
    public void BackupRoot_AvoidsOneDrive()
    {
        string root = HonourSaveBackup.DefaultBackupRoot();
        Assert.EndsWith(HonourSaveBackup.BackupSubfolder, root);
        Assert.False(HonourSaveBackup.IsOneDrivePath(root), root);
        Assert.True(HonourSaveBackup.IsOneDrivePath(Path.Combine(Path.GetTempPath(), "OneDrive", "Documents")));
    }

    [Fact, Trait("Category", "Core")]
    public void DiskSpacePerBackup_IsAboutTheSaveSize()
    {
        using var env = new Env();
        env.AddRun(SampleId);
        env.Run();
        long bytes = Directory.GetFiles(env.Backups, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Assert.InRange(bytes, new FileInfo(SampleLsv).Length, new FileInfo(SampleLsv).Length + 200_000);
    }

    [Fact, Trait("Category", "Core")]
    public void FullDisk_IsReported_AndNoPartialBackupIsKept()
    {
        string small = Environment.GetEnvironmentVariable("BG3_TEST_SMALL_DISK") ?? "";
        if (!Directory.Exists(small) || new DriveInfo(small).TotalSize > 64L * 1024 * 1024) return;
        using var env = new Env();
        env.AddRun(SampleId);
        string root = Path.Combine(small, Guid.NewGuid().ToString("N"), "Honour Mode Backups");
        var report = HonourSaveBackup.Run(env.Story, root);
        Assert.Equal(HonourBackupOutcome.CouldNotBackUp, report.Outcome);
        Assert.Contains("disk is full", report.Message);
        Assert.False(Directory.Exists(root) && Directory.GetFileSystemEntries(root).Length > 0);
    }

    [Fact, Trait("Category", "Core")]
    public void SaveOpenForWritingByAnotherHandle_CanStillBeBackedUp()
    {
        using var env = new Env();
        string run = env.AddRun(SampleId);
        using (var game = new FileStream(Path.Combine(run, "HonourMode.lsv"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            var report = env.Run();
            Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        }
    }
}
