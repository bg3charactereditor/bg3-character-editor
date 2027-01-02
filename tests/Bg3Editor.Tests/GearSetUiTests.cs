using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>Build gear sets window at the default 1080x680 size.</summary>
public class GearSetUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string Save = "/tmp/bg3-test-saves/tavtest.lsv";

    private static bool _started;
    private static void Start()
    {
        if (_started) return;
        HeadlessTestApp.BuildAvaloniaApp().SetupWithoutStarting();
        _started = true;
    }

    private static void Pump()
    {
        for (int i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static MainWindow Open(string character)
    {
        Start();
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { Save });
        Pump();
        var list = window.FindControl<ComboBox>("CharacterList")!;
        var items = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
        list.SelectedItem = items.First(c => c.DisplayName == character);
        Pump();
        window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("InventoryTab");
        Pump();
        return window;
    }

    private static GearSetsWindow OpenGear(MainWindow window)
    {
        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "GearSetsButton");
        Assert.True(button.IsEnabled);
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        var dialog = window.OwnedWindows.OfType<GearSetsWindow>().Single();
        Pump();
        return dialog;
    }

    private static void SelectBuild(GearSetsWindow dialog, string id)
    {
        var list = dialog.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "GearBuildList");
        var item = list.Items.OfType<ListBoxItem>().First(i => i.Tag is GearBuild b && b.Id == id);
        list.SelectedItem = item;
        Pump();
    }

    private static List<ItemAddition> Pending(MainWindow window, string entity)
    {
        var dict = (Dictionary<string, List<ItemAddition>>)typeof(MainWindow).GetField("_pendingAdds", All)!.GetValue(window)!;
        return dict.TryGetValue(entity, out var list) ? list : new List<ItemAddition>();
    }

    [Fact, Trait("Category", "Core")]
    public void Inventory_tab_has_the_build_gear_sets_button_and_window_opens_at_1080x680()
    {
        var window = Open("Lae'zel");
        Assert.Equal(1080, window.Width);
        var dialog = OpenGear(window);
        Assert.True(dialog.IsVisible);
        var list = dialog.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "GearBuildList");
        var headers = list.Items.OfType<ListBoxItem>().Where(i => !i.IsEnabled).Select(i => (i.Content as TextBlock)?.Text).ToList();
        Assert.Contains("Suggested for Lae'zel", headers);
        Assert.Contains("Single-class builds", headers);
        Assert.Contains("Multiclass builds", headers);
        var first = list.Items.OfType<ListBoxItem>().First(i => i.Tag is GearBuild);
        Assert.Equal("fighter-two-handed", ((GearBuild)first.Tag!).Id);
        Assert.Equal("fighter-two-handed", dialog.SelectedBuild!.Id);
        // Optional boxes start off.
        Assert.False(dialog.GetVisualDescendants().OfType<CheckBox>().First(c => c.Name == "GearScoresOption").IsChecked);
        Assert.False(dialog.GetVisualDescendants().OfType<CheckBox>().First(c => c.Name == "GearLevelOption").IsChecked);
        Assert.False(dialog.GetVisualDescendants().OfType<CheckBox>().First(c => c.Name == "GearActFilter").IsChecked);
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => (t.Text ?? "").Contains("nothing is equipped automatically"));
        dialog.Close(null);
        window.Close();
        Pump();
    }

    [Fact, Trait("Category", "Core")]
    public void Search_filters_the_build_list()
    {
        var window = Open("Tav Test");
        var dialog = OpenGear(window);
        var search = dialog.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "GearBuildSearch");
        search.Text = "wizard";
        Pump();
        var list = dialog.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "GearBuildList");
        var builds = list.Items.OfType<ListBoxItem>().Where(i => i.Tag is GearBuild).Select(i => ((GearBuild)i.Tag!).Id).ToList();
        Assert.NotEmpty(builds);
        Assert.All(builds, id => Assert.Contains("wizard", GearSetCatalog.FindBuild(id)!.DisplayName, StringComparison.OrdinalIgnoreCase));
        dialog.Close(null);
        window.Close();
        Pump();
    }

    [Fact, Trait("Category", "Core")]
    public void Add_checked_items_queues_them_through_the_pending_list_for_the_selected_character_only()
    {
        var window = Open("Lae'zel");
        var selected = (PartyMember)typeof(MainWindow).GetField("_selected", All)!.GetValue(window)!;
        var dialog = OpenGear(window);
        dialog.GetVisualDescendants().OfType<RadioButton>().First(r => r.Name == "GearStageMid").IsChecked = true;
        Pump();
        var add = dialog.GetVisualDescendants().OfType<Button>().First(b => b.Name == "GearAddButton");
        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        var expected = GearSetCatalog.FindBuild("fighter-two-handed")!.Set("mid")!.Items;
        var queued = Pending(window, selected.EntityId);
        // Items Lae'zel already carries start unticked, so the queued count can be lower than the set size.
        Assert.InRange(queued.Count, 1, expected.Count);
        Assert.All(queued, q => Assert.Contains(expected, i => i.Template == q.Template));
        var loaded = (LoadedSave)typeof(MainWindow).GetField("_loaded", All)!.GetValue(window)!;
        foreach (var other in loaded.Characters.Where(c => c.EntityId != selected.EntityId))
            Assert.Empty(Pending(window, other.EntityId));
        var queuedList = window.FindControl<ListBox>("QueuedItemsList")!;
        Assert.True(queuedList.IsVisible);
        window.Close();
        Pump();
    }

    [Fact, Trait("Category", "Core")]
    public void Lowering_scores_needs_the_confirmation_tick()
    {
        var window = Open("Lae'zel");
        var dialog = OpenGear(window);
        var scores = dialog.GetVisualDescendants().OfType<CheckBox>().First(c => c.Name == "GearScoresOption");
        scores.IsChecked = true;
        Pump();
        var confirm = dialog.GetVisualDescendants().OfType<CheckBox>().First(c => c.Name == "GearConfirmLower");
        var plan = dialog.Plan!;
        if (plan.AnyScoreLowers)
        {
            Assert.True(confirm.IsVisible);
            dialog.GetVisualDescendants().OfType<Button>().First(b => b.Name == "GearAddButton")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.True(dialog.IsVisible);
            Assert.Null(dialog.Result);
            confirm.IsChecked = true;
            Pump();
        }
        dialog.GetVisualDescendants().OfType<Button>().First(b => b.Name == "GearAddButton")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.False(dialog.IsVisible);
        window.Close();
        Pump();
    }

    [Fact, Trait("Category", "Core")]
    public void Nothing_in_the_gear_window_sits_under_the_scrollbar()
    {
        var window = Open("Lae'zel");
        var dialog = OpenGear(window);
        SelectBuild(dialog, "rogue-thief");
        var scroll = dialog.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "GearScroll");
        int overlaps = 0;
        foreach (var atEnd in new[] { false, true })
        {
            if (atEnd) scroll.ScrollToEnd();
            Pump();
            var bar = scroll.GetVisualDescendants().OfType<ScrollBar>()
                .FirstOrDefault(b => b.Orientation == Avalonia.Layout.Orientation.Vertical && b.IsVisible && b.Bounds.Height > 20);
            if (bar == null) continue;
            var barRect = new Rect(bar.TranslatePoint(new Point(0, 0), dialog)!.Value, bar.Bounds.Size);
            foreach (var c in scroll.GetVisualDescendants().OfType<Control>())
            {
                if (!(c is Button || c is ComboBox || c is CheckBox || c is TextBox)) continue;
                if (c.GetVisualAncestors().Any(a => a is ScrollBar)) continue;
                if (!c.IsEffectivelyVisible || c.Bounds.Width <= 0) continue;
                var rect = new Rect(c.TranslatePoint(new Point(0, 0), dialog)!.Value, c.Bounds.Size);
                if (rect.Right > barRect.Left + 0.5 && rect.Left < barRect.Right && rect.Bottom > barRect.Top && rect.Top < barRect.Bottom)
                {
                    overlaps++;
                    Console.WriteLine("overlap " + c.GetType().Name + " " + c.Name + " right " + rect.Right + " barLeft " + barRect.Left + " top " + rect.Top);
                }
            }
        }
        Assert.Equal(0, overlaps);
        dialog.Close(null);
        window.Close();
        Pump();
    }
}
