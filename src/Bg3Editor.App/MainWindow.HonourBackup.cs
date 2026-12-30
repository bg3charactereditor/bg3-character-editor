using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Bg3Editor.Core;

namespace Bg3Editor.App;

public partial class MainWindow
{
    /// <summary>Test hooks: folders used instead of the real saves and backup folders.</summary>
    internal static string? HonourBackupStoryFolderForTests;
    internal static string? HonourBackupRootForTests;
    internal static string? HonourBackupProfileForTests;
    internal static bool HonourBackupDisabledForTests;

    private TextBlock? _honourBackupStatus;
    private Button? _honourBackupFolderButton;
    private string _honourBackupRoot = "";
    internal Task? HonourBackupTask { get; private set; }
    internal HonourBackupReport? LastHonourBackupReport { get; private set; }

    /// <summary>Adds the Honour Mode backup status line and its folder button under the backup note.</summary>
    internal void InstallHonourBackupUi()
    {
        if (_honourBackupStatus != null) return;
        if (BackupNoteText.Parent is not StackPanel header) return;
        _honourBackupStatus = new TextBlock
        {
            Name = "HonourBackupStatusText",
            Text = "Honour Mode backup: checking...",
            FontSize = 11,
            Foreground = HeaderMutedBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        _honourBackupFolderButton = new Button
        {
            Name = "HonourBackupFolderButton",
            Content = "Open Honour backups",
            FontSize = 11,
            Padding = new Avalonia.Thickness(8, 2),
            Margin = new Avalonia.Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(_honourBackupFolderButton, "Open the folder where copies of your Honour Mode saves are kept.");
        _honourBackupFolderButton.Click += OnOpenHonourBackups;
        var row = new DockPanel { Name = "HonourBackupRow" };
        DockPanel.SetDock(_honourBackupFolderButton, Dock.Right);
        row.Children.Add(_honourBackupFolderButton);
        row.Children.Add(_honourBackupStatus);
        int index = header.Children.IndexOf(BackupNoteText);
        header.Children.Insert(index + 1, row);
    }

    private IBrush? HeaderMutedBrush() => BackupNoteText.Foreground;

    /// <summary>Starts the Honour Mode backup scan in the background, so the window opens without waiting for it.</summary>
    internal void StartHonourBackupScan()
    {
        if (HonourBackupDisabledForTests || _honourBackupStatus == null) return;
        string story = HonourBackupStoryFolderForTests ?? _storyFolder;
        string root;
        try { root = HonourBackupRootForTests ?? HonourSaveBackup.DefaultBackupRoot(); }
        catch (Exception) { root = ""; }
        _honourBackupRoot = root;
        string? profile = HonourBackupProfileForTests;
        HonourBackupTask = Task.Run(() =>
        {
            HonourBackupReport report;
            try
            {
                report = HonourSaveBackup.Run(story, string.IsNullOrEmpty(root) ? null : root, profile);
            }
            catch (Exception ex)
            {
                report = new HonourBackupReport
                {
                    Outcome = HonourBackupOutcome.CouldNotBackUp,
                    Message = "Honour Mode backup: could not back up (" + ex.GetType().Name + ").",
                    BackupRoot = root
                };
            }
            Dispatcher.UIThread.Post(() =>
            {
                LastHonourBackupReport = report;
                if (_honourBackupStatus != null) _honourBackupStatus.Text = report.Message;
            });
        });
    }

    private void OnOpenHonourBackups(object? sender, RoutedEventArgs e)
    {
        try
        {
            string root = string.IsNullOrEmpty(_honourBackupRoot) ? HonourSaveBackup.DefaultBackupRoot() : _honourBackupRoot;
            // Only the backup folder is created here, never anything in the saves folder.
            Directory.CreateDirectory(root);
            Process.Start(new ProcessStartInfo { FileName = root, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            if (_honourBackupStatus != null)
                _honourBackupStatus.Text = "Honour Mode backup: the backup folder could not be opened (" + ex.GetType().Name + ").";
        }
    }
}
