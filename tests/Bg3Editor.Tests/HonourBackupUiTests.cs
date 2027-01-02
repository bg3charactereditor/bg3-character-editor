using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>The Honour Mode backup status line and folder button in the window.</summary>
public class HonourBackupUiTests
{
    private static readonly string SampleLsv = Environment.GetEnvironmentVariable("BG3_TEST_HONOUR_SAMPLE") ?? Path.Combine(Environment.GetEnvironmentVariable("BG3_TEST_SAVES_ROOT") ?? ".", "honour-test/original/HonourMode.lsv");
    private const string SampleId = "09cf2673-34ac-af74-3048-8fff251a6d13";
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

    private static string WaitForStatus(MainWindow window)
    {
        for (int i = 0; i < 200; i++)
        {
            Pump();
            string text = window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "HonourBackupStatusText")?.Text ?? "";
            if (text.Length > 0 && !text.Contains("checking")) return text;
            Thread.Sleep(50);
        }
        return window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "HonourBackupStatusText")?.Text ?? "";
    }

    [Fact, Trait("Category", "Core")]
    public void Window_ShowsHonourBackupStatus_AndFolderButton()
    {
        Start();
        string root = Path.Combine(Path.GetTempPath(), "honour-backup-ui", Guid.NewGuid().ToString("N"));
        string story = Path.Combine(root, "Story");
        Directory.CreateDirectory(Path.Combine(story, SampleId + "__HonourMode"));
        File.Copy(SampleLsv, Path.Combine(story, SampleId + "__HonourMode", "HonourMode.lsv"));
        MainWindow.HonourBackupStoryFolderForTests = story;
        MainWindow.HonourBackupRootForTests = Path.Combine(root, "Honour Mode Backups");
        MainWindow.HonourBackupProfileForTests = Path.Combine(root, "missing-profile8.lsf");
        try
        {
            var window = new MainWindow { Width = 1080, Height = 680 };
            window.Show();
            Pump();
            Assert.NotNull(window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "HonourBackupStatusText"));
            var button = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "HonourBackupFolderButton");
            Assert.NotNull(button);
            Assert.True(button!.IsVisible);
            string status = WaitForStatus(window);
            Assert.Equal("Honour Mode backup: backed up 1 Honour save.", status);
            Assert.Empty(window.OwnedWindows);
            window.Close();

            var again = new MainWindow { Width = 1080, Height = 680 };
            again.Show();
            Pump();
            Assert.Equal("Honour Mode backup: already backed up (nothing changed).", WaitForStatus(again));
            Assert.Empty(again.OwnedWindows);
            again.Close();
        }
        finally
        {
            MainWindow.HonourBackupStoryFolderForTests = null;
            MainWindow.HonourBackupRootForTests = null;
            MainWindow.HonourBackupProfileForTests = null;
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Window_OpensWithoutWaitingForTheBackup()
    {
        Start();
        string root = Path.Combine(Path.GetTempPath(), "honour-backup-ui", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Story"));
        Directory.CreateDirectory(Path.Combine(root, "Story"));
        MainWindow.HonourBackupStoryFolderForTests = Path.Combine(root, "Story");
        MainWindow.HonourBackupRootForTests = Path.Combine(root, "Honour Mode Backups");
        try
        {
            var window = new MainWindow { Width = 1080, Height = 680 };
            window.Show();
            Pump();
            Assert.True(window.IsVisible);
            Assert.Contains("no Honour Mode saves found", WaitForStatus(window));
            window.Close();
        }
        finally
        {
            MainWindow.HonourBackupStoryFolderForTests = null;
            MainWindow.HonourBackupRootForTests = null;
        }
    }
}
