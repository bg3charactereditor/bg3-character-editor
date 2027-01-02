using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>Each Honour run keeps its 10 newest verified backups, grouped in a folder named after the character.</summary>
public class HonourBackupRetentionTests : IDisposable
{
    private static readonly string SampleLsv = Sample("BG3_TEST_HONOUR_SAMPLE", "honour-test/original/HonourMode.lsv");
    private static readonly string OldHonour = Sample("BG3_TEST_OLD_HONOUR", "release-v1.2.0-work/stress/infolders/honour/honour.lsv");
    private const string SampleId = "09cf2673-34ac-af74-3048-8fff251a6d13";
    private const string OldId = "ed6fecd1-2779-5650-98b1-aed68b27fc10";

    private static string Sample(string variable, string relative)
    {
        string? direct = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrWhiteSpace(direct)) return direct;
        string? root = Environment.GetEnvironmentVariable("BG3_TEST_SAVES_ROOT");
        return string.IsNullOrWhiteSpace(root) ? relative : Path.Combine(root, relative);
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "honour-retention-tests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _trashed = new();
    private string Profile => Path.Combine(_root, "PlayerProfiles", "Public");
    private string Story => Path.Combine(Profile, "Savegames", "Story");
    private string Backups => Path.Combine(_root, "backups", "Honour Mode Backups");
    private string Trash => Path.Combine(_root, "trash");

    public HonourBackupRetentionTests()
    {
        Directory.CreateDirectory(Story);
        // Stand-in for the Recycle Bin: moves the folder into a test trash folder.
        HonourBackupRetention.RecycleOverrideForTests = folder =>
        {
            Directory.CreateDirectory(Trash);
            Directory.Move(folder, Path.Combine(Trash, Guid.NewGuid().ToString("N") + " " + Path.GetFileName(folder)));
            _trashed.Add(folder);
            return true;
        };
    }

    public void Dispose()
    {
        HonourBackupRetention.RecycleOverrideForTests = null;
        try { Directory.Delete(_root, true); } catch { }
    }

    private string AddRun(string id, string? source = null)
    {
        string folder = Path.Combine(Story, id + "__HonourMode");
        Directory.CreateDirectory(folder);
        File.Copy(source ?? SampleLsv, Path.Combine(folder, "HonourMode.lsv"));
        return folder;
    }

    private static void Change(string run, int n) => File.WriteAllText(Path.Combine(run, "change.txt"), "change " + n);

    private HonourBackupReport Run() => HonourSaveBackup.Run(Story, Backups, Path.Combine(Profile, "missing-profile8.lsf"));

    private string[] Groups() => Directory.Exists(Backups)
        ? Directory.GetDirectories(Backups).Where(d => !Path.GetFileName(d).StartsWith(".")).OrderBy(d => d).ToArray()
        : Array.Empty<string>();

    private static string[] Dated(string group) => Directory.Exists(group)
        ? Directory.GetDirectories(group).Where(d => !Path.GetFileName(d).StartsWith(".")).Select(Path.GetFileName).OrderBy(d => d, StringComparer.Ordinal).ToArray()!
        : Array.Empty<string>();

    private string GroupOf(string id) => Assert.Single(Groups(), g => Directory.GetDirectories(g).Any(d => Directory.Exists(Path.Combine(d, id + "__HonourMode"))));

    private void MakeBackups(string run, int count, int start = 0)
    {
        for (int i = start; i < start + count; i++)
        {
            if (i > 0) Change(run, i);
            var r = Run();
            Assert.Equal(HonourBackupOutcome.BackedUp, r.Outcome);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Backups_AreGroupedByCharacterName_AndShortGuid()
    {
        string run = AddRun(SampleId);
        Run();
        string group = Assert.Single(Groups());
        Assert.Equal("Honour - 09cf2673", Path.GetFileName(group));
        string dated = Assert.Single(Dated(group));
        Assert.True(File.Exists(Path.Combine(group, dated, SampleId + "__HonourMode", "HonourMode.lsv")));
        Assert.True(File.Exists(Path.Combine(group, dated, SampleId + "__HonourMode.backup-record.json")));
        Assert.True(Directory.Exists(run));
    }

    [Fact, Trait("Category", "Core")]
    public void EleventhBackup_MovesOnlyTheOldest_ToTheRecycleBin()
    {
        string run = AddRun(SampleId);
        MakeBackups(run, 10);
        string group = GroupOf(SampleId);
        var before = Dated(group);
        Assert.Equal(10, before.Length);
        Assert.Empty(_trashed);

        Change(run, 11);
        var report = Run();
        Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        var after = Dated(group);
        Assert.Equal(10, after.Length);
        Assert.Single(_trashed);
        Assert.DoesNotContain(before[0], after);
        foreach (var kept in before.Skip(1)) Assert.Contains(kept, after);
        Assert.Contains("1 older backup moved to", report.Message);
        Assert.Single(Directory.GetDirectories(Trash));
    }

    [Fact, Trait("Category", "Core")]
    public void TwoRuns_KeepTenEach()
    {
        string a = AddRun(SampleId);
        string b = AddRun(OldId, OldHonour);
        for (int i = 0; i < 12; i++)
        {
            if (i > 0) { Change(a, i); Change(b, i); }
            Assert.Equal(HonourBackupOutcome.BackedUp, Run().Outcome);
        }
        Assert.Equal(2, Groups().Length);
        Assert.Equal(10, Dated(GroupOf(SampleId)).Length);
        Assert.Equal(10, Dated(GroupOf(OldId)).Length);
        Assert.Equal(4, _trashed.Count);
    }

    [Fact, Trait("Category", "Core")]
    public void SameCharacterName_InTwoRuns_KeepsSeparateFolders_WithTenEach()
    {
        Assert.NotEqual(HonourBackupRetention.GroupName("Honour", SampleId), HonourBackupRetention.GroupName("Honour", OldId));
        Assert.Equal("Honour - 09cf2673", HonourBackupRetention.GroupName("Honour", SampleId));

        // Both saves carry the leader name "Honour"? Use the sample twice under different session folders only if
        // the session check allows it. The older Honour save has its own session id; compare leader names.
        string a = AddRun(SampleId);
        string b = AddRun(OldId, OldHonour);
        MakeBackups(a, 1);
        // Force b to change independently.
        Change(b, 1);
        Run();
        var groups = Groups().Select(Path.GetFileName).ToArray();
        Assert.Equal(2, groups.Length);
        Assert.Contains(groups, g => g!.EndsWith("09cf2673"));
        Assert.Contains(groups, g => g!.EndsWith("ed6fecd1"));
    }

    [Fact, Trait("Category", "Core")]
    public void UnchangedRun_DoesNotPrune()
    {
        string run = AddRun(SampleId);
        MakeBackups(run, 10);
        // Add an 11th verified backup by hand is not needed: make recycle fail so 11 remain, then run unchanged.
        HonourBackupRetention.RecycleOverrideForTests = _ => false;
        Change(run, 11);
        Run();
        string group = GroupOf(SampleId);
        Assert.Equal(11, Dated(group).Length);
        var report = Run();
        Assert.Equal(HonourBackupOutcome.AlreadyBackedUp, report.Outcome);
        Assert.Equal(11, Dated(group).Length);
        Assert.DoesNotContain("moved", report.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void FailedBackup_DoesNotPrune()
    {
        string run = AddRun(SampleId);
        MakeBackups(run, 10);
        HonourBackupRetention.RecycleOverrideForTests = _ => false;
        Change(run, 11);
        Run();
        string group = GroupOf(SampleId);
        Assert.Equal(11, Dated(group).Length);

        Change(run, 12);
        int calls = 0;
        var report = HonourSaveBackup.Run(Story, Backups, Path.Combine(Profile, "missing-profile8.lsf"), folder =>
        {
            calls++;
            File.AppendAllText(Path.Combine(folder, "HonourMode.lsv"), "x");
        });
        Assert.Equal(HonourBackupOutcome.CouldNotBackUp, report.Outcome);
        Assert.Equal(11, Dated(group).Length);
    }

    [Fact, Trait("Category", "Core")]
    public void DamagedCopies_AreNotCounted_AndNotRemoved()
    {
        string run = AddRun(SampleId);
        MakeBackups(run, 10);
        string group = GroupOf(SampleId);
        string oldest = Dated(group)[0];
        // Damage the newest backup.
        string newest = Dated(group)[^1];
        File.WriteAllText(Path.Combine(group, newest, SampleId + "__HonourMode", "HonourMode.lsv"), "damaged");
        Change(run, 11);
        var report = Run();
        Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        // 9 good + 1 new = 10 good, so nothing is pruned, and the damaged copy stays.
        Assert.Empty(_trashed);
        Assert.Equal(11, Dated(group).Length);
        Assert.Contains(oldest, Dated(group));
        Assert.Equal("damaged", File.ReadAllText(Path.Combine(group, newest, SampleId + "__HonourMode", "HonourMode.lsv")));
    }

    [Fact, Trait("Category", "Core")]
    public void ForeignFoldersAndFiles_AreLeftAlone()
    {
        string run = AddRun(SampleId);
        MakeBackups(run, 10);
        string group = GroupOf(SampleId);
        string foreign = Path.Combine(Backups, "My own copies");
        Directory.CreateDirectory(Path.Combine(foreign, "2020-01-01 000000"));
        File.WriteAllText(Path.Combine(foreign, "2020-01-01 000000", "note.txt"), "mine");
        string foreignFile = Path.Combine(Backups, "readme.txt");
        File.WriteAllText(foreignFile, "mine");
        string insideGroup = Path.Combine(group, "notes.txt");
        File.WriteAllText(insideGroup, "mine");
        // A dated-looking folder inside the run folder without our record.
        string noRecord = Path.Combine(group, "2019-01-01 000000");
        Directory.CreateDirectory(Path.Combine(noRecord, SampleId + "__HonourMode"));

        Change(run, 11);
        Run();
        Assert.Single(_trashed);
        Assert.True(File.Exists(Path.Combine(foreign, "2020-01-01 000000", "note.txt")));
        Assert.True(File.Exists(foreignFile));
        Assert.True(File.Exists(insideGroup));
        Assert.True(Directory.Exists(noRecord));
        Assert.Equal(11, Dated(group).Length); // 10 kept + the folder without a record
        Assert.True(Directory.Exists(run));
    }

    [Fact, Trait("Category", "Core")]
    public void RecycleFailure_LeavesTheOldBackupInPlace_AndSaysSo()
    {
        string run = AddRun(SampleId);
        MakeBackups(run, 10);
        HonourBackupRetention.RecycleOverrideForTests = _ => false;
        Change(run, 11);
        var report = Run();
        Assert.Equal(HonourBackupOutcome.BackedUp, report.Outcome);
        Assert.Equal(11, Dated(GroupOf(SampleId)).Length);
        Assert.Contains("could not be moved", report.Message);
        Assert.Contains("left in place", report.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void RenamedCharacter_KeepsUsingTheSameRunFolder()
    {
        string run = AddRun(SampleId);
        Run();
        string group = Assert.Single(Groups());
        string renamed = Path.Combine(Backups, "Old Name - 09cf2673");
        Directory.Move(group, renamed);
        Change(run, 2);
        Run();
        Assert.Single(Groups());
        Assert.Equal(2, Dated(renamed).Length);
    }

    [Fact, Trait("Category", "Core")]
    public void EarlierFlatBackups_AreStillRecognised_AndCounted()
    {
        string run = AddRun(SampleId);
        Run();
        string group = Assert.Single(Groups());
        // Turn the grouped backup into the earlier layout: dated folder directly in the backup root.
        string dated = Assert.Single(Dated(group));
        Directory.Move(Path.Combine(group, dated), Path.Combine(Backups, dated));
        Directory.Delete(group, true);
        var report = Run();
        Assert.Equal(HonourBackupOutcome.AlreadyBackedUp, report.Outcome);
    }

    [Fact, Trait("Category", "Core")]
    public void RealTrash_OnThisSystem_MovesTheOldestAway_AndKeepsItRecoverable()
    {
        if (OperatingSystem.IsWindows()) return;
        HonourBackupRetention.RecycleOverrideForTests = null;
        string? oldData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string data = Path.Combine(_root, "xdg");
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", data);
        try
        {
            string run = AddRun(SampleId);
            MakeBackups(run, 11);
            string group = GroupOf(SampleId);
            Assert.Equal(10, Dated(group).Length);
            string files = Path.Combine(data, "Trash", "files");
            string moved = Assert.Single(Directory.GetDirectories(files));
            Assert.True(File.Exists(Path.Combine(moved, SampleId + "__HonourMode", "HonourMode.lsv")));
            string info = Assert.Single(Directory.GetFiles(Path.Combine(data, "Trash", "info")));
            Assert.Contains("Path=" + group.Replace(" ", "%20") + "/", File.ReadAllText(info));
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", oldData);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void LinkedFolders_AreNotFollowedOrRemoved()
    {
        string run = AddRun(SampleId);
        MakeBackups(run, 10);
        string outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
        Directory.CreateSymbolicLink(Path.Combine(Backups, "Linked - 09cf2673"), outside);
        string group = GroupOf(SampleId);
        Directory.CreateSymbolicLink(Path.Combine(group, "2020-01-01 000000"), outside);
        Change(run, 11);
        Run();
        Assert.Single(_trashed);
        Assert.True(File.Exists(Path.Combine(outside, "keep.txt")));
        Assert.True(Directory.Exists(Path.Combine(group, "2020-01-01 000000")));
    }

    [Fact, Trait("Category", "Core")]
    public void Names_AreSanitised()
    {
        Assert.Equal("A_B_C", HonourBackupRetention.Sanitize("A/B:C"));
        Assert.Equal("", HonourBackupRetention.Sanitize("  .. "));
        Assert.Equal("_CON", HonourBackupRetention.Sanitize("CON"));
        Assert.Equal(SampleId, HonourBackupRetention.GroupName("", SampleId));
    }
}
