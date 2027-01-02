using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>v1.1.0: the save box shows the save that is open, including one opened with Browse..., and keeps showing it after Refresh list and Reload.</summary>
public class V110SaveBoxUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string StoryTagsCheck = "/tmp/bg3-test-saves/story-tags-check.lsv";
    private const string OtherSave = "/tmp/bg3-test-saves/faithwarden-check.lsv";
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

    private static void WaitForList(MainWindow window)
    {
        for (int i = 0; i < 100; i++)
        {
            Pump();
            string status = window.FindControl<TextBlock>("StatusText")!.Text ?? "";
            if (!status.StartsWith("Looking for saves", StringComparison.Ordinal) && !status.Contains("Reading save details")) return;
            Thread.Sleep(50);
        }
    }

    private static MainWindow NewWindow()
    {
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        WaitForList(window);
        return window;
    }

    /// <summary>Opens a save the way Browse... does: straight through OpenSave.</summary>
    private static void OpenLikeBrowse(MainWindow window, string path)
    {
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { path });
        Pump();
    }

    private static ObservableCollection<SaveRow> Rows(MainWindow window) =>
        (ObservableCollection<SaveRow>)typeof(MainWindow).GetField("_saveRows", All)!.GetValue(window)!;

    private static LoadedSave Loaded(MainWindow window) => (LoadedSave)typeof(MainWindow).GetField("_loaded", All)!.GetValue(window)!;

    private static ComboBox SaveList(MainWindow window) => window.FindControl<ComboBox>("SaveList")!;

    private static SaveRow RowFor(string path, string name) => new()
    {
        FolderPath = Path.GetDirectoryName(path)!,
        LsvPath = path,
        SavedAtText = "",
        SaveName = name,
        Leader = "",
        DetailsLoaded = true
    };

    private static void AddPendingTag(MainWindow window)
    {
        var list = window.FindControl<ComboBox>("CharacterList")!;
        var items = ((IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
        list.SelectedItem = items.First(c => c.StoryTags.Any(id => TagCatalog.GameName(id) == "REALLY_WYLL"));
        Pump();
        window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("TagsTab");
        Pump();
        window.FindControl<ComboBox>("SafeTagBox")!.SelectedIndex = 0;
        Pump();
        var add = window.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string) == "Add tag");
        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
    }

    private static int PendingTagAdds(MainWindow window) =>
        ((Dictionary<string, List<string>>)typeof(MainWindow).GetField("_pendingTagAdds", All)!.GetValue(window)!).Values.Sum(v => v.Count);

    [Fact, Trait("Category", "Core")]
    public void A_save_opened_with_Browse_that_is_in_the_list_is_selected_without_loading_it_again()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = NewWindow();
            var rows = Rows(window);
            rows.Clear();
            var listed = RowFor(StoryTagsCheck, "Listed story tags check");
            rows.Add(listed);
            rows.Add(RowFor(OtherSave, "Other save"));
            Pump();
            Assert.Null(SaveList(window).SelectedItem);

            OpenLikeBrowse(window, StoryTagsCheck);
            Assert.Same(listed, SaveList(window).SelectedItem);
            Assert.Equal(2, rows.Count);

            // Selecting it must not open it again, so a pending change stays.
            AddPendingTag(window);
            Assert.Equal(1, PendingTagAdds(window));
            var loadedBefore = Loaded(window);
            typeof(MainWindow).GetMethod("ShowOpenSaveInList", All)!.Invoke(window, null);
            Pump();
            Assert.Same(loadedBefore, Loaded(window));
            Assert.Equal(1, PendingTagAdds(window));
            Assert.Same(listed, SaveList(window).SelectedItem);
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void A_save_opened_with_Browse_from_outside_the_list_shows_its_name_and_keeps_pending_changes()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = NewWindow();
            var rows = Rows(window);
            rows.Clear();
            rows.Add(RowFor(OtherSave, "Other save"));
            Pump();

            OpenLikeBrowse(window, StoryTagsCheck);
            var selected = Assert.IsType<SaveRow>(SaveList(window).SelectedItem);
            Assert.Equal(Loaded(window).SaveName, selected.SaveName);
            Assert.False(string.IsNullOrWhiteSpace(selected.SaveName));
            Assert.Equal(StoryTagsCheck, selected.LsvPath);
            Assert.Equal(2, rows.Count);

            AddPendingTag(window);
            Assert.Equal(1, PendingTagAdds(window));
            var loadedBefore = Loaded(window);
            typeof(MainWindow).GetMethod("ShowOpenSaveInList", All)!.Invoke(window, null);
            Pump();
            Assert.Same(loadedBefore, Loaded(window));
            Assert.Equal(1, PendingTagAdds(window));
            Assert.Same(selected, SaveList(window).SelectedItem);
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Refresh_list_and_Reload_keep_showing_the_open_save()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = NewWindow();
            OpenLikeBrowse(window, StoryTagsCheck);
            string name = Loaded(window).SaveName;
            Assert.Equal(name, Assert.IsType<SaveRow>(SaveList(window).SelectedItem).SaveName);

            AddPendingTag(window);
            Assert.Equal(1, PendingTagAdds(window));
            var loadedBefore = Loaded(window);

            typeof(MainWindow).GetMethod("OnRefresh", All)!.Invoke(window, new object?[] { null, null });
            WaitForList(window);
            var afterRefresh = Assert.IsType<SaveRow>(SaveList(window).SelectedItem);
            Assert.Equal(name, afterRefresh.SaveName);
            Assert.Same(loadedBefore, Loaded(window));
            Assert.Equal(1, PendingTagAdds(window));

            // Reload opens the save again on purpose and discards unwritten changes, but the box still shows it.
            typeof(MainWindow).GetMethod("OnReload", All)!.Invoke(window, new object?[] { null, null });
            WaitForList(window);
            Assert.Equal(name, Assert.IsType<SaveRow>(SaveList(window).SelectedItem).SaveName);
            window.Close();
        });
    }
}
