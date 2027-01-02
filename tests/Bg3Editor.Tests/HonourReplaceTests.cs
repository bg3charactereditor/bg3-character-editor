using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>Honour Mode Replace and Restore.</summary>
[Collection("HonourReplace")]
public class HonourReplaceTests : IDisposable
{
    private static readonly string SavesRoot = Environment.GetEnvironmentVariable("BG3_TEST_SAVES_ROOT") ?? TestData.Root;
    private static readonly string SampleLsv = Path.Combine(SavesRoot, "honour-test/original/HonourMode.lsv");
    private static readonly string SampleProfile = Path.Combine(SavesRoot, "honour-test/original/profile8.lsf");
    private static readonly string Resaved = Path.Combine(SavesRoot, "honour-test/after-resave/HonourMode.lsv");
    private static readonly string NormalSave = Path.Combine(SavesRoot, "release-v1.2.0-work/stress/infolders/tav-bv821/tav-bv821.lsv");
    private const string Id = "09cf2673-34ac-af74-3048-8fff251a6d13";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "honour-replace-tests", Guid.NewGuid().ToString("N"));
    private string ProfileDir => Path.Combine(_root, "PlayerProfiles", "Public");
    private string Story => Path.Combine(ProfileDir, "Savegames", "Story");
    private string Run => Path.Combine(Story, Id + "__HonourMode");
    private string Lsv => Path.Combine(Run, "HonourMode.lsv");
    private string Webp => Path.Combine(Run, "HonourMode.WebP");
    private string Profile => Path.Combine(ProfileDir, "profile8.lsf");
    private string Backups => Path.Combine(_root, "backups", "Honour Mode Backups");

    public HonourReplaceTests()
    {
        HonourReplace.GameRunningOverrideForTests = () => false;
        Directory.CreateDirectory(Run);
        File.Copy(SampleLsv, Lsv);
        File.WriteAllBytes(Webp, Enumerable.Range(0, 500).Select(i => (byte)(i * 7)).ToArray());
        File.Copy(SampleProfile, Profile);
    }

    public void Dispose()
    {
        HonourReplace.GameRunningOverrideForTests = null;
        HonourReplace.DuringBackupForTests = null;
        HonourReplace.BeforeSwapForTests = null;
        HonourReplace.SwapOverrideForTests = null;
        HonourReplace.AfterSwapForTests = null;
        try { Directory.Delete(_root, true); } catch { }
    }

    private static string Hash(string p)
    {
        using var s = File.OpenRead(p);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    private HonourOpenState Open() => HonourReplace.Recognize(Lsv) ?? throw new Exception("not recognized");

    private static SaveEditRequest Gold(int gold, LoadedSave loaded) => new()
    {
        Characters = [new CharacterEdit { EntityId = loaded.Characters[0].EntityId, Gold = gold }]
    };

    private SaveEditRequest Edit(int gold) => Gold(gold, new SaveService().Load(Lsv));

    private HonourReplaceResult DoReplace(HonourOpenState o, int gold = 4321) =>
        HonourReplace.Replace(o, Edit(gold), Backups, Profile);

    private string[] BackupFolders()
    {
        if (!Directory.Exists(Backups)) return [];
        return Directory.GetDirectories(Backups)
            .SelectMany(g => Directory.GetDirectories(g).Where(d => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(d), @"^\d{4}-\d{2}-\d{2} \d{6}")))
            .Concat(Directory.GetDirectories(Backups).Where(d => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(d), @"^\d{4}-\d{2}-\d{2} \d{6}")))
            .ToArray();
    }

    private bool NoTempLeft() =>
        !Directory.GetFileSystemEntries(Story).Any(e => Path.GetFileName(e).StartsWith(".bg3editor-replace-")) &&
        !Directory.GetFileSystemEntries(Run).Any(e => Path.GetFileName(e).StartsWith(".bg3editor-replace-"));

    [Fact, Trait("Category", "Core")]
    public void Success_ReplacesOnlyTheLsv_WithBackupFirst()
    {
        var o = Open();
        string webp = Hash(Webp), prof = Hash(Profile), before = Hash(Lsv);
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.Replaced, r.Outcome);
        Assert.NotEqual(before, Hash(Lsv));
        Assert.Equal(r.NewHash, Hash(Lsv));
        Assert.Equal(webp, Hash(Webp));
        Assert.Equal(prof, Hash(Profile));
        Assert.NotNull(r.BackupFolder);
        Assert.Equal(before, Hash(Path.Combine(r.BackupFolder!, Id + "__HonourMode", "HonourMode.lsv")));
        Assert.Equal(prof, Hash(Path.Combine(r.BackupFolder!, "profile8.lsf")));
        Assert.Contains(r.BackupFolder!, r.Message);
        Assert.Equal(4321, new SaveService().Load(Lsv).Characters[0].Gold);
        Assert.True(HonourSaveBackup.IsConfirmedHonourRun(Lsv, Id));
        Assert.True(NoTempLeft());
        Assert.Equal(new[] { "HonourMode.WebP", "HonourMode.lsv" }, Directory.GetFiles(Run).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact, Trait("Category", "Core")]
    public void RepeatedReplaces_WithoutReopeningByHand()
    {
        var o = Open();
        var r1 = DoReplace(o, 1111);
        Assert.Equal(HonourReplaceOutcome.Replaced, r1.Outcome);
        // The editor keeps going from the replaced save: it re-reads the state itself.
        var o2 = Open();
        var r2 = DoReplace(o2, 2222);
        Assert.Equal(HonourReplaceOutcome.Replaced, r2.Outcome);
        var o3 = Open();
        var r3 = DoReplace(o3, 3333);
        Assert.Equal(HonourReplaceOutcome.Replaced, r3.Outcome);
        Assert.Equal(3333, new SaveService().Load(Lsv).Characters[0].Gold);
        Assert.Equal(3, BackupFolders().Length);
        // Using the stale first state is refused.
        var stale = DoReplace(o, 4444);
        Assert.Equal(HonourReplaceOutcome.Refused, stale.Outcome);
        Assert.Equal(3333, new SaveService().Load(Lsv).Characters[0].Gold);
    }

    // Leftovers from an earlier Replace or Restore that was killed just before the swap.
    // Replace and Restore leave only ".bg3editor-replace-<id>" folders in Story and ".bg3editor-replace-<id>.tmp" files in the run folder.
    private (string storyDir, string storyFile, string runTmp, string runTmp2) MakeLeftovers()
    {
        string storyDir = Path.Combine(Story, ".bg3editor-replace-" + Guid.NewGuid().ToString("N"));
        string inner = Path.Combine(storyDir, "Story", "HonourMode");
        Directory.CreateDirectory(inner);
        File.Copy(SampleLsv, Path.Combine(inner, "HonourMode.lsv"));
        Directory.CreateDirectory(Path.Combine(storyDir, "export-backup"));
        string storyFile = Path.Combine(Story, ".bg3editor-replace-" + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(storyFile, "left over");
        string runTmp = Path.Combine(Run, ".bg3editor-replace-" + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllBytes(runTmp, File.ReadAllBytes(SampleLsv).Take(4096).ToArray());
        string runTmp2 = Path.Combine(Run, ".bg3editor-replace-" + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(runTmp2, "");
        foreach (var p in new[] { storyFile, runTmp, runTmp2 })
            File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddHours(-2));
        return (storyDir, storyFile, runTmp, runTmp2);
    }

    private static Dictionary<string, string> TreeHashes(params string[] paths)
    {
        var d = new Dictionary<string, string>();
        foreach (var p in paths)
        {
            if (File.Exists(p)) d[p] = Hash(p);
            else foreach (var f in Directory.GetFiles(p, "*", SearchOption.AllDirectories)) d[f] = Hash(f);
        }
        return d;
    }

    [Fact, Trait("Category", "Core")]
    public void LeftoversFromKilledReplace_DoNotBlockReplace_AndAreLeftAlone()
    {
        var left = MakeLeftovers();
        var leftHashes = TreeHashes(left.storyDir, left.storyFile, left.runTmp, left.runTmp2);
        string before = Hash(Lsv), webp = Hash(Webp), prof = Hash(Profile);

        var o = Open();
        var r = DoReplace(o, 5150);
        Assert.True(r.Outcome == HonourReplaceOutcome.Replaced, r.Outcome + ": " + r.Message);
        Assert.Equal(r.NewHash, Hash(Lsv));
        Assert.Equal(5150, new SaveService().Load(Lsv).Characters[0].Gold);
        Assert.True(HonourSaveBackup.IsConfirmedHonourRun(Lsv, Id));
        Assert.Equal(webp, Hash(Webp));
        Assert.Equal(prof, Hash(Profile));
        Assert.Equal(before, Hash(Path.Combine(r.BackupFolder!, Id + "__HonourMode", "HonourMode.lsv")));
        // The leftovers are not touched, and no new temp entries are left behind.
        Assert.Equal(leftHashes, TreeHashes(left.storyDir, left.storyFile, left.runTmp, left.runTmp2));
        var temps = Directory.GetFileSystemEntries(Story).Concat(Directory.GetFileSystemEntries(Run))
            .Where(e => Path.GetFileName(e).StartsWith(".bg3editor-replace-")).OrderBy(e => e, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { left.storyDir, left.storyFile, left.runTmp, left.runTmp2 }.OrderBy(e => e, StringComparer.Ordinal).ToArray(), temps);

        // A second Replace, and a Restore, still work with the leftovers present.
        var r2 = DoReplace(Open(), 6160);
        Assert.Equal(HonourReplaceOutcome.Replaced, r2.Outcome);
        Assert.Equal(6160, new SaveService().Load(Lsv).Characters[0].Gold);
        var o3 = Open();
        var choice = HonourReplace.ListBackups(o3, Backups).Single(c => c.SaveHash.Equals(before, StringComparison.OrdinalIgnoreCase));
        var back = HonourReplace.Restore(o3, choice.DatedFolder, Backups, Profile);
        Assert.Equal(HonourReplaceOutcome.Restored, back.Outcome);
        Assert.Equal(before, Hash(Lsv));
        Assert.Equal(leftHashes, TreeHashes(left.storyDir, left.storyFile, left.runTmp, left.runTmp2));
    }

    [Fact, Trait("Category", "Core")]
    public void LeftoversAppearingAfterOpen_DoNotCountAsTheSaveChanging()
    {
        var o = Open();
        MakeLeftovers();
        var r = DoReplace(o, 7170);
        Assert.True(r.Outcome == HonourReplaceOutcome.Replaced, r.Outcome + ": " + r.Message);
        Assert.Equal(7170, new SaveService().Load(Lsv).Characters[0].Gold);
    }

    [Fact, Trait("Category", "Core")]
    public void GameRunning_Refuses_NothingChanged()
    {
        var o = Open();
        string before = Hash(Lsv);
        HonourReplace.GameRunningOverrideForTests = () => true;
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.Refused, r.Outcome);
        Assert.Equal(HonourReplace.GameRunningText, r.Message);
        Assert.Equal(before, Hash(Lsv));
        Assert.Empty(BackupFolders());
    }

    [Fact, Trait("Category", "Core")]
    public void GameStartsJustBeforeReplace_Refuses()
    {
        var o = Open();
        string before = Hash(Lsv);
        HonourReplace.BeforeSwapForTests = _ => HonourReplace.GameRunningOverrideForTests = () => true;
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.Refused, r.Outcome);
        Assert.Equal(HonourReplace.GameRunningText, r.Message);
        Assert.Equal(before, Hash(Lsv));
        Assert.True(NoTempLeft());
    }

    [Fact, Trait("Category", "Core")]
    public void GameSavesOnExit_AfterEditorOpened_RefusesAndKeepsNewerSave()
    {
        var o = Open();
        // The game writes a newer save (same size class, different content) as it exits, then closes.
        File.Copy(Resaved, Lsv, overwrite: true);
        File.SetLastWriteTimeUtc(Lsv, DateTime.UtcNow.AddHours(-5)); // time alone would not show it
        string newer = Hash(Lsv);
        Assert.Equal("925F09DFD60A66F6ADDBCAA187CE5B3AF8AE9E1D70F37BE355616EF0F157AD7C", newer);
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.Refused, r.Outcome);
        Assert.Equal(HonourReplace.ChangedText, r.Message);
        Assert.Contains("Open the save again", r.Message);
        Assert.Equal(newer, Hash(Lsv));
        Assert.Empty(BackupFolders());
    }

    [Fact, Trait("Category", "Core")]
    public void SaveChangesDuringBackup_Stops()
    {
        var o = Open();
        HonourReplace.DuringBackupForTests = _ => File.Copy(Resaved, Lsv, overwrite: true);
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.Refused, r.Outcome);
        Assert.Equal(HonourReplace.ChangedText, r.Message);
        Assert.Equal(Hash(Resaved), Hash(Lsv));
        Assert.True(NoTempLeft());
    }

    [Fact, Trait("Category", "Core")]
    public void SaveChangesJustBeforeReplace_Stops()
    {
        var o = Open();
        HonourReplace.BeforeSwapForTests = _ => File.Copy(Resaved, Lsv, overwrite: true);
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.Refused, r.Outcome);
        Assert.Equal(Hash(Resaved), Hash(Lsv));
        Assert.True(NoTempLeft());
    }

    [Fact, Trait("Category", "Core")]
    public void LockedFile_Refuses()
    {
        var o = Open();
        string before = Hash(Lsv);
        var edits = Edit(5);
        HonourReplaceResult r;
        using (var locked = new FileStream(Lsv, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = HonourReplace.Replace(o, edits, Backups, Profile);
        // On Linux file sharing is advisory, so a sharing lock cannot be simulated there.
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(HonourReplaceOutcome.Refused, r.Outcome);
            Assert.Equal(HonourReplace.LockedText, r.Message);
        }
        Assert.Equal(before, Hash(Lsv));
    }

    [Fact, Trait("Category", "Core")]
    public void FailedBackup_ChangesNothing()
    {
        var o = Open();
        string before = Hash(Lsv);
        // A file where the backup folder should be makes the backup fail.
        Directory.CreateDirectory(Path.GetDirectoryName(Backups)!);
        File.WriteAllText(Backups, "not a folder");
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.Refused, r.Outcome);
        Assert.StartsWith("The backup could not be made", r.Message);
        Assert.Contains("Nothing was changed", r.Message);
        Assert.Equal(before, Hash(Lsv));
    }

    [Fact, Trait("Category", "Core")]
    public void MissingProfile_Refuses()
    {
        var o = Open();
        string before = Hash(Lsv);
        File.Delete(Profile);
        var r = HonourReplace.Replace(o, Edit(5), Backups, Profile);
        Assert.Equal(HonourReplaceOutcome.Refused, r.Outcome);
        Assert.Equal(before, Hash(Lsv));
    }

    [Fact, Trait("Category", "Core")]
    public void FailureDuringReplace_OriginalIntact()
    {
        var o = Open();
        string before = Hash(Lsv);
        HonourReplace.SwapOverrideForTests = (_, _) => false;
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.FailedOriginalIntact, r.Outcome);
        Assert.Contains("unchanged", r.Message);
        Assert.Equal(before, Hash(Lsv));
        Assert.True(NoTempLeft());
    }

    [Fact, Trait("Category", "Core")]
    public void FailureAfterReplace_OriginalPutBack()
    {
        var o = Open();
        string before = Hash(Lsv);
        HonourReplace.AfterSwapForTests = p => File.WriteAllBytes(p, [1, 2, 3]);
        var r = DoReplace(o);
        HonourReplace.AfterSwapForTests = null;
        Assert.Equal(HonourReplaceOutcome.FailedOriginalRestored, r.Outcome);
        Assert.Equal(before, Hash(Lsv));
        Assert.True(NoTempLeft());
    }

    [Fact, Trait("Category", "Core")]
    public void FailedRun_Refuses_ProfileUntouched()
    {
        var o = Open();
        string before = Hash(Lsv);
        MakeFailedProfile(Profile, Id);
        string prof = Hash(Profile);
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.Refused, r.Outcome);
        Assert.Equal(HonourReplace.FailedRunText, r.Message);
        Assert.Equal(before, Hash(Lsv));
        Assert.Equal(prof, Hash(Profile));
    }

    [Fact, Trait("Category", "Core")]
    public void OtherFailedRun_DoesNotBlock()
    {
        var o = Open();
        MakeFailedProfile(Profile, "11111111-2222-3333-4444-555555555555");
        var r = DoReplace(o);
        Assert.Equal(HonourReplaceOutcome.Replaced, r.Outcome);
    }

    [Fact, Trait("Category", "Core")]
    public void NonHonourSaves_NotOffered()
    {
        Assert.NotNull(HonourReplace.Recognize(Lsv));
        // Normal save in Story
        if (File.Exists(NormalSave))
        {
            string f = Path.Combine(Story, "abc__Quicksave");
            Directory.CreateDirectory(f);
            File.Copy(NormalSave, Path.Combine(f, "Quicksave.lsv"));
            Assert.Null(HonourReplace.Recognize(Path.Combine(f, "Quicksave.lsv")));
        }
        // Separate edited copy of the Honour save
        string e = Path.Combine(Story, Id + "__HonourMode - Edited 1");
        Directory.CreateDirectory(e);
        File.Copy(SampleLsv, Path.Combine(e, "HonourMode - Edited 1.lsv"));
        Assert.Null(HonourReplace.Recognize(Path.Combine(e, "HonourMode - Edited 1.lsv")));
        // Honour save outside a Story folder
        string outside = Path.Combine(_root, "Elsewhere", Id + "__HonourMode");
        Directory.CreateDirectory(outside);
        File.Copy(SampleLsv, Path.Combine(outside, "HonourMode.lsv"));
        Assert.Null(HonourReplace.Recognize(Path.Combine(outside, "HonourMode.lsv")));
    }

    [Fact, Trait("Category", "Core")]
    public void SeparateEditedCopy_StillWorksForHonourSave()
    {
        string before = Hash(Lsv);
        var loaded = new SaveService().Load(Lsv);
        var result = new SaveService().Export(Lsv, Edit(777), Path.Combine(_root, "normal-backups"));
        Assert.Equal(before, Hash(Lsv));
        Assert.Contains("Edited", result.NewSaveName);
        Assert.True(File.Exists(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv")));
        Assert.Equal(loaded.Characters.Count, new SaveService().Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv")).Characters.Count);
    }

    [Fact, Trait("Category", "Core")]
    public void TenBackupLimit_KeepsTheBackupJustMade()
    {
        string original = Hash(Lsv);
        var hashes = new List<string>();
        for (int i = 1; i <= 12; i++)
        {
            var o = Open();
            var r = DoReplace(o, 1000 + i);
            Assert.Equal(HonourReplaceOutcome.Replaced, r.Outcome);
            Assert.True(Directory.Exists(r.BackupFolder), "backup " + i + " still present");
            string backed = Hash(Path.Combine(r.BackupFolder!, Id + "__HonourMode", "HonourMode.lsv"));
            Assert.Equal(i == 1 ? original : hashes[^1], backed);
            hashes.Add(Hash(Lsv));
            Assert.True(BackupFolders().Length <= 10, "count " + BackupFolders().Length);
        }
        Assert.Equal(10, BackupFolders().Length);
    }

    [Fact, Trait("Category", "Core")]
    public void Restore_PutsBackupBack_AfterBackingUpCurrent()
    {
        string original = Hash(Lsv);
        var r1 = DoReplace(Open(), 555);
        Assert.Equal(HonourReplaceOutcome.Replaced, r1.Outcome);
        string edited = Hash(Lsv);
        var o = Open();
        var list = HonourReplace.ListBackups(o, Backups);
        Assert.Single(list);
        var rr = HonourReplace.Restore(o, list[0].DatedFolder, Backups, Profile);
        Assert.Equal(HonourReplaceOutcome.Restored, rr.Outcome);
        Assert.Equal(original, Hash(Lsv));
        Assert.Equal(edited, Hash(Path.Combine(rr.BackupFolder!, Id + "__HonourMode", "HonourMode.lsv")));
        Assert.True(File.Exists(Path.Combine(list[0].DatedFolder, Id + "__HonourMode", "HonourMode.lsv")));
        Assert.True(NoTempLeft());
    }

    [Fact, Trait("Category", "Core")]
    public void Restore_RefusesWhenGameRunning_OrChanged()
    {
        DoReplace(Open(), 555);
        string edited = Hash(Lsv);
        var o = Open();
        var list = HonourReplace.ListBackups(o, Backups);
        HonourReplace.GameRunningOverrideForTests = () => true;
        Assert.Equal(HonourReplaceOutcome.Refused, HonourReplace.Restore(o, list[0].DatedFolder, Backups, Profile).Outcome);
        HonourReplace.GameRunningOverrideForTests = () => false;
        File.Copy(Resaved, Lsv, true);
        Assert.Equal(HonourReplaceOutcome.Refused, HonourReplace.Restore(o, list[0].DatedFolder, Backups, Profile).Outcome);
        Assert.Equal(Hash(Resaved), Hash(Lsv));
        Assert.NotEqual(edited, Hash(Lsv));
    }

    /// <summary>Writes a copy of profile8.lsf with the session added to DisabledSingleSaveSessions.</summary>
    internal static void MakeFailedProfile(string profile, string session)
    {
        // Use the editor's own profile reader/writer path: add the session by round-tripping through LSLib.
        byte[] bytes = File.ReadAllBytes(profile);
        using var input = new MemoryStream(bytes);
        var reader = new LSLib.LS.LSFReader(input);
        var resource = reader.Read();
        var settings = new LSLib.LS.NodeSerializationSettings();
        bool added = false;
        void Walk(LSLib.LS.Node node)
        {
            if (!added && node.Name == "DisabledSingleSaveSessions")
            {
                var child = new LSLib.LS.Node { Name = "Save", Parent = node };
                var proto = node.Children.Values.SelectMany(v => v).FirstOrDefault();
                if (proto != null)
                {
                    child.Name = proto.Name;
                    foreach (var a in proto.Attributes)
                        child.Attributes[a.Key] = a.Value;
                }
                var attr = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString);
                attr.FromString(session, settings);
                var u = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.UUID);
                u.FromString(session, settings);
                child.Attributes["UUID"] = u;
                child.Attributes[proto?.Attributes.FirstOrDefault(a => Guid.TryParse(a.Value.AsString(settings), out _)).Key ?? "Object"] = attr;
                if (!node.Children.TryGetValue(child.Name, out var lst)) { lst = new List<LSLib.LS.Node>(); node.Children[child.Name] = lst; }
                lst.Add(child);
                added = true;
            }
            foreach (var c in node.Children.Values.SelectMany(v => v)) Walk(c);
        }
        if (!resource.Regions.Values.Any(r => r.Name == "DisabledSingleSaveSessions"))
        {
            var region = resource.Regions.Values.First();
            var node = new LSLib.LS.Node { Name = "DisabledSingleSaveSessions", Parent = region };
            region.Children["DisabledSingleSaveSessions"] = [node];
        }
        foreach (var r in resource.Regions.Values) Walk(r);
        Assert.True(added);
        using var output = new MemoryStream();
        var writer = new LSLib.LS.LSFWriter(output) { Version = (LSLib.LS.Enums.LSFVersion)BitConverter.ToUInt32(bytes, 4), Compression = LSLib.LS.CompressionMethod.Zstd };
        writer.Write(resource);
        File.WriteAllBytes(profile, output.ToArray());
        Assert.Contains(HonourProfile.Read(profile).Sessions, s => s.Equals(session, StringComparison.OrdinalIgnoreCase));
    }
}
