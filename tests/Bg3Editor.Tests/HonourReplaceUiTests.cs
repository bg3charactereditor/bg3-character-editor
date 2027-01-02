using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

[Collection("HonourReplace")]
public class HonourReplaceUiTests
{
    private static readonly string SavesRoot = Environment.GetEnvironmentVariable("BG3_TEST_SAVES_ROOT") ?? TestData.Root;
    private static readonly string SampleLsv = Path.Combine(SavesRoot, "honour-test/original/HonourMode.lsv");
    private static readonly string SampleProfile = Path.Combine(SavesRoot, "honour-test/original/profile8.lsf");
    private static readonly string NormalSave = Path.Combine(SavesRoot, "release-v1.2.0-work/stress/infolders/tav-bv821/tav-bv821.lsv");
    private const string Id = "09cf2673-34ac-af74-3048-8fff251a6d13";
    private static readonly object Gate = new();
    private static bool _started;

    private static void Start()
    {
        lock (Gate)
        {
            if (_started) return;
            HeadlessTestApp.BuildAvaloniaApp().SetupWithoutStarting();
            _started = true;
        }
    }

    private static void Pump()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static T? Named<T>(Visual v, string name) where T : Control =>
        v.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name);

    [Fact, Trait("Category", "Core")]
    public void Replace_IsOfferedOnlyForHonourSaveInStory()
    {
        Start();
        HonourReplace.GameRunningOverrideForTests = () => false;
        string root = Path.Combine(Path.GetTempPath(), "honour-replace-ui", Guid.NewGuid().ToString("N"));
        string profileDir = Path.Combine(root, "PlayerProfiles", "Public");
        string story = Path.Combine(profileDir, "Savegames", "Story");
        string run = Path.Combine(story, Id + "__HonourMode");
        Directory.CreateDirectory(run);
        File.Copy(SampleLsv, Path.Combine(run, "HonourMode.lsv"));
        File.Copy(SampleProfile, Path.Combine(profileDir, "profile8.lsf"));
        MainWindow.HonourBackupStoryFolderForTests = story;
        MainWindow.HonourBackupRootForTests = Path.Combine(root, "Honour Mode Backups");
        MainWindow.HonourBackupProfileForTests = Path.Combine(profileDir, "profile8.lsf");
        MainWindow.HonourReplaceBackupRootForTests = Path.Combine(root, "Honour Mode Backups");
        MainWindow.HonourReplaceProfileForTests = Path.Combine(profileDir, "profile8.lsf");
        try
        {
            var window = new MainWindow { Width = 1180, Height = 760 };
            window.Show();
            Pump();
            Assert.False(window.HonourReplaceOffered);

            Invoke(window, "OpenSave", Path.Combine(run, "HonourMode.lsv"));
            Pump();
            Assert.True(window.HonourReplaceOffered);
            var note = Named<TextBlock>(window, "HonourReplaceNote");
            Assert.NotNull(note);
            Assert.Contains("Honour Mode uses only the one original save", note!.Text);
            Assert.Contains("hasn't been tested", note.Text);
            Assert.True(Named<Button>(window, "SaveButton")!.IsVisible);

            Assert.True(File.Exists(NormalSave), "normal sample save missing: " + NormalSave);
            {
                string nf = Path.Combine(story, "abc__Quicksave");
                Directory.CreateDirectory(nf);
                File.Copy(NormalSave, Path.Combine(nf, "Quicksave.lsv"));
                Invoke(window, "OpenSave", Path.Combine(nf, "Quicksave.lsv"));
                Pump();
                Assert.False(window.HonourReplaceOffered);
            }
            window.Close();

            var confirm = new HonourReplaceConfirmWindow(HonourReplaceConfirmWindow.ReplaceLines, "Replace Honour Save", "Replace the Honour save");
            confirm.Show();
            Pump();
            confirm.Close();
        }
        finally
        {
            HonourReplace.GameRunningOverrideForTests = null;
            MainWindow.HonourBackupStoryFolderForTests = null;
            MainWindow.HonourBackupRootForTests = null;
            MainWindow.HonourBackupProfileForTests = null;
            MainWindow.HonourReplaceBackupRootForTests = null;
            MainWindow.HonourReplaceProfileForTests = null;
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void Invoke(MainWindow w, string method, string arg) =>
        typeof(MainWindow).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, [arg]);

}
