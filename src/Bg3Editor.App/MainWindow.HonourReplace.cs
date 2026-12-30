using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Bg3Editor.Core;

namespace Bg3Editor.App;

public partial class MainWindow
{
    internal const string HonourNoteText =
        "This is an Honour Mode save. Honour Mode uses only the one original save. " +
        "\"Save Edited Copy\" still makes a separate copy, but loading a separate copy in Honour Mode hasn't been tested. " +
        "\"Replace Honour Save\" puts your changes into the Honour save itself, after backing it up.";

    internal static string? HonourReplaceBackupRootForTests;
    internal static string? HonourReplaceProfileForTests;
    /// <summary>Test hook: answers the confirmation instead of showing it.</summary>
    internal static Func<bool>? HonourConfirmOverrideForTests;

    private HonourOpenState? _honourOpen;
    private StackPanel? _honourReplacePanel;
    private Button? _honourReplaceButton;
    private Button? _honourRestoreButton;
    internal HonourReplaceResult? LastHonourReplaceResult { get; private set; }
    internal bool HonourReplaceOffered => _honourReplacePanel?.IsVisible == true;

    internal void InstallHonourReplaceUi()
    {
        if (_honourReplacePanel != null) return;
        if (SaveButton.Parent is not StackPanel buttons) return;
        _honourReplaceButton = new Button
        {
            Name = "HonourReplaceButton",
            Content = "Replace Honour Save",
            FontSize = 14,
            Padding = new Thickness(14, 7),
            IsEnabled = false
        };
        ToolTip.SetTip(_honourReplaceButton, "Put your changes into this Honour Mode save itself. A backup is made first. Close the game before using it.");
        _honourReplaceButton.Click += OnHonourReplace;
        _honourRestoreButton = new Button
        {
            Name = "HonourRestoreButton",
            Content = "Restore Honour Backup...",
            Padding = new Thickness(12, 6),
            IsEnabled = false
        };
        ToolTip.SetTip(_honourRestoreButton, "Put one of the backups of this Honour Mode save back. The current save is backed up first.");
        _honourRestoreButton.Click += OnHonourRestore;
        var note = new TextBlock
        {
            Name = "HonourReplaceNote",
            Text = HonourNoteText,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = StatusText.Foreground
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(_honourReplaceButton);
        row.Children.Add(_honourRestoreButton);
        _honourReplacePanel = new StackPanel { Name = "HonourReplacePanel", Spacing = 4, IsVisible = false };
        _honourReplacePanel.Children.Add(note);
        _honourReplacePanel.Children.Add(row);
        if (StatusText.Parent is StackPanel outer && outer.Children.Contains(StatusText))
            outer.Children.Insert(outer.Children.IndexOf(StatusText), _honourReplacePanel);
        else
            buttons.Children.Add(_honourReplacePanel);
    }

    /// <summary>Called whenever a save is opened or fails to open. Records the Honour save's SHA-256 values.</summary>
    internal void UpdateHonourReplaceUi()
    {
        InstallHonourReplaceUi();
        _honourOpen = null;
        if (_honourReplacePanel == null) return;
        if (_loaded != null)
            _honourOpen = HonourReplace.Recognize(_loaded.SourcePath);
        bool offer = _honourOpen != null;
        _honourReplacePanel.IsVisible = offer;
        OriginalNoteText.Text = offer
            ? "Your original save is never changed by Save Edited Copy. For this Honour Mode save, Replace Honour Save replaces it after making a backup."
            : "Your original save is never changed. Edits are written as a new save, and a backup is made first.";
        if (_honourReplaceButton != null) _honourReplaceButton.IsEnabled = offer;
        if (_honourRestoreButton != null) _honourRestoreButton.IsEnabled = offer;
    }

    private string? HonourBackupRoot() => HonourReplaceBackupRootForTests ?? HonourBackupRootForTests;
    private string? HonourProfilePath() => HonourReplaceProfileForTests ?? HonourBackupProfileForTests;

    private async void OnHonourReplace(object? sender, RoutedEventArgs e)
    {
        if (_loaded == null || _honourOpen == null) return;
        if (_selected != null && !TryKeepChanges()) return;
        foreach (var pair in _pendingAdds)
        {
            var edit = _pending.Values.FirstOrDefault(c => c.EntityId == pair.Key);
            if (edit == null)
            {
                edit = new CharacterEdit { EntityId = pair.Key };
                _pending[pair.Key] = edit;
            }
            edit.AddedItems = pair.Value.ToList();
            edit.EquipKeepTemplates = _equipKeep.TryGetValue(pair.Key, out var keep) ? keep.ToList() : new List<string>();
        }
        if (!TryKeepPartyChanges()) return;
        var storyWarnings = new List<string>();
        foreach (var edit in _pending.Values)
        {
            var stored = _loaded?.Characters.FirstOrDefault(c => c.EntityId == edit.EntityId)?.StoryTags ?? new List<string>();
            foreach (var warning in TagCatalog.StoryWarnings(edit.AddedTags, edit.RemovedTags, stored))
                if (!storyWarnings.Contains(warning)) storyWarnings.Add(warning);
        }
        foreach (var edit in _pending.Values) edit.ConfirmStoryTags = false;
        if (storyWarnings.Count > 0)
        {
            bool confirmed = await new ConfirmStoryTagsWindow(storyWarnings).ShowDialog<bool>(this);
            if (!confirmed)
            {
                StatusText.Text = "Nothing was changed. Story tag changes need Save anyway in the confirmation window.";
                return;
            }
            foreach (var edit in _pending.Values) edit.ConfirmStoryTags = true;
        }
        var equipWarnings = new List<string>();
        foreach (var edit in _pending.Values)
            if (edit.AddedItems != null && edit.AddedItems.Any(a => a.EquipGearSlot.Length > 0) && _equipWarnings.TryGetValue(edit.EntityId, out var ws))
                equipWarnings.AddRange(ws);
        if (equipWarnings.Count > 0)
        {
            bool go = await new ConfirmStoryTagsWindow(equipWarnings, "Proficiency warning",
                "Equip it for me will put on gear these characters are not proficient with. In the game that means disadvantage, and no spellcasting in armour or with a shield they are not proficient with. The editor only places the items; you can change them in the game.")
                .ShowDialog<bool>(this);
            if (!go)
            {
                StatusText.Text = "Nothing was changed. The proficiency warning needs Save anyway, or remove the queued items.";
                return;
            }
        }

        bool ok = await ConfirmHonour(HonourReplaceConfirmWindow.ReplaceLines, "Replace Honour Save", "Replace the Honour save");
        if (!ok)
        {
            StatusText.Text = "Nothing was changed. The Honour save was not replaced.";
            return;
        }

        var request = new SaveEditRequest
        {
            Characters = _pending.Values.ToList(),
            Inspiration = _pendingInspiration,
            Tadpoles = _pendingTadpoles,
            HonourRuleset = _pendingHonour,
            Difficulty = _pendingDifficulty,
            PlayHours = _pendingPlayHours,
            PlayMinutes = _pendingPlayMinutes,
            SyncHeader = _pendingSyncHeader,
            GameFolder = _gameFolder
        };
        var opened = _honourOpen;
        string? root = HonourBackupRoot();
        string? profile = HonourProfilePath();
        SetHonourBusy(true);
        StatusText.Text = "Replacing the Honour save. The window stays usable while this finishes.";
        var progress = new Progress<string>(m => StatusText.Text = m);
        HonourReplaceResult result;
        try
        {
            result = await Task.Run(() => HonourReplace.Replace(opened, request, root, profile, progress));
        }
        catch (Exception ex)
        {
            result = new HonourReplaceResult { Outcome = HonourReplaceOutcome.FailedOriginalNotVerified, Message = "The replace stopped with an error (" + ex.GetType().Name + "). Check the Honour save before playing." };
        }
        LastHonourReplaceResult = result;
        FinishHonourAction(result);
    }

    private async void OnHonourRestore(object? sender, RoutedEventArgs e)
    {
        if (_loaded == null || _honourOpen == null) return;
        var opened = _honourOpen;
        string? root = HonourBackupRoot();
        string? profile = HonourProfilePath();
        List<HonourBackupChoice> choices;
        try { choices = await Task.Run(() => HonourReplace.ListBackups(opened, root)); }
        catch { choices = new List<HonourBackupChoice>(); }
        if (choices.Count == 0)
        {
            StatusText.Text = "No checked backups of this Honour save were found. Nothing was changed.";
            return;
        }
        var picker = new HonourRestorePickerWindow(choices);
        var chosen = await picker.ShowDialog<HonourBackupChoice?>(this);
        if (chosen == null)
        {
            StatusText.Text = "Nothing was changed. No backup was restored.";
            return;
        }
        bool ok = await ConfirmHonour(HonourReplaceConfirmWindow.RestoreLines(chosen.Label), "Restore Honour Backup", "Restore this backup");
        if (!ok)
        {
            StatusText.Text = "Nothing was changed. No backup was restored.";
            return;
        }
        SetHonourBusy(true);
        var progress = new Progress<string>(m => StatusText.Text = m);
        HonourReplaceResult result;
        try
        {
            result = await Task.Run(() => HonourReplace.Restore(opened, chosen.DatedFolder, root, profile, progress));
        }
        catch (Exception ex)
        {
            result = new HonourReplaceResult { Outcome = HonourReplaceOutcome.FailedOriginalNotVerified, Message = "The restore stopped with an error (" + ex.GetType().Name + "). Check the Honour save before playing." };
        }
        LastHonourReplaceResult = result;
        FinishHonourAction(result);
    }

    private async Task<bool> ConfirmHonour(IReadOnlyList<string> lines, string title, string action)
    {
        if (HonourConfirmOverrideForTests != null) return HonourConfirmOverrideForTests();
        return await new HonourReplaceConfirmWindow(lines, title, action).ShowDialog<bool>(this);
    }

    private void SetHonourBusy(bool busy)
    {
        SaveButton.IsEnabled = !busy && _loaded != null;
        EditorPanel.IsEnabled = !busy && _selected != null;
        if (_honourReplaceButton != null) _honourReplaceButton.IsEnabled = !busy && _honourOpen != null;
        if (_honourRestoreButton != null) _honourRestoreButton.IsEnabled = !busy && _honourOpen != null;
        SaveProgress.IsVisible = busy;
    }

    /// <summary>After a replace or restore that changed the save, read it again so the user can keep editing without reopening it by hand.</summary>
    private void FinishHonourAction(HonourReplaceResult result)
    {
        string path = _loaded?.SourcePath ?? "";
        bool reread = result.Changed || result.Outcome == HonourReplaceOutcome.FailedOriginalRestored
            || (result.Outcome == HonourReplaceOutcome.Refused && result.Message == HonourReplace.ChangedText);
        if (reread && path.Length > 0)
        {
            OpenSave(path);
        }
        SetHonourBusy(false);
        StatusText.Text = result.Message;
    }
}

internal sealed class HonourReplaceConfirmWindow : Window
{
    public static readonly string[] ReplaceLines =
    [
        "This replaces your Honour Mode save with the edited version. Honour Mode uses only this one save.",
        "A backup of the current Honour save and profile8.lsf is made first, and checked.",
        "Honour Mode saves automatically when you quit or return to the main menu, so close the game completely before you replace the save.",
        "Steam Cloud and Larian cross-save should be off, because they could bring the old save back."
    ];

    public static string[] RestoreLines(string label) =>
    [
        "This puts the backup from " + label + " back as your Honour Mode save.",
        "The current Honour save and profile8.lsf are backed up first, and checked.",
        "Honour Mode saves automatically when you quit or return to the main menu, so close the game completely before you restore the save.",
        "Steam Cloud and Larian cross-save should be off, because they could bring the old save back."
    ];

    public HonourReplaceConfirmWindow(IReadOnlyList<string> lines, string title, string action)
    {
        Name = "HonourReplaceConfirmWindow";
        Title = title;
        Width = 620;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var list = new StackPanel { Spacing = 8 };
        foreach (var line in lines)
            list.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap });
        var go = new Button { Name = "HonourConfirmButton", Content = action, Margin = new Thickness(0, 0, 8, 0) };
        go.Click += (_, _) => Close(true);
        var cancel = new Button { Name = "HonourCancelButton", Content = "Cancel", IsDefault = true, IsCancel = true };
        cancel.Click += (_, _) => Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(go);
        buttons.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(list);
        Content = root;
    }
}

internal sealed class HonourRestorePickerWindow : Window
{
    public HonourRestorePickerWindow(IReadOnlyList<HonourBackupChoice> choices)
    {
        Name = "HonourRestorePickerWindow";
        Title = "Restore Honour Backup";
        Width = 560;
        Height = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var list = new ListBox { Name = "HonourBackupList" };
        foreach (var c in choices) list.Items.Add(new ListBoxItem { Content = c.Label + "   (save " + c.SaveHash[..8] + ")", Tag = c });
        list.SelectedIndex = 0;
        var go = new Button { Content = "Choose this backup", Margin = new Thickness(0, 0, 8, 0) };
        go.Click += (_, _) => Close((list.SelectedItem as ListBoxItem)?.Tag as HonourBackupChoice);
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(go);
        buttons.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        var top = new DockPanel();
        var intro = new TextBlock { Text = "Choose the backup to put back as your Honour Mode save. Newest first.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(intro, Dock.Top);
        top.Children.Add(intro);
        top.Children.Add(list);
        root.Children.Add(top);
        Content = root;
    }
}
