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

/// <summary>v1.1.0: at the default window size, nothing on a tab sits under the vertical scrollbar.</summary>
public class V110ScrollbarLayoutTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string StoryTagsCheck = "/tmp/bg3-test-saves/story-tags-check.lsv";

    private static bool _started;
    private static void Start()
    {
        if (_started) return;
        HeadlessTestApp.BuildAvaloniaApp().SetupWithoutStarting();
        _started = true;
    }

    private static void Pump()
    {
        for (int i = 0; i < 8; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static Rect BoundsIn(Visual v, Visual root)
    {
        var p = v.TranslatePoint(new Point(0, 0), root)!.Value;
        return new Rect(p, v.Bounds.Size);
    }

    private static ScrollBar? VerticalBar(ScrollViewer sv) =>
        sv.GetVisualDescendants().OfType<ScrollBar>()
            .FirstOrDefault(b => b.Orientation == Avalonia.Layout.Orientation.Vertical && b.IsVisible && b.Bounds.Height > 20
                && b.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault() == sv);

    /// <summary>Controls whose right edge reaches into the scrollbar column while they are vertically beside it.</summary>
    private static List<string> Under(MainWindow window, ScrollViewer sv, Func<Control, bool> pick)
    {
        var bar = VerticalBar(sv);
        Assert.NotNull(bar);
        var barRect = BoundsIn(bar!, window);
        var view = BoundsIn(sv, window);
        var hits = new List<string>();
        foreach (var c in sv.GetVisualDescendants().OfType<Control>().Where(pick))
        {
            if (!c.IsEffectivelyVisible || c.Bounds.Width <= 0) continue;
            if (c.GetVisualAncestors().Any(a => a is ScrollBar)) continue;
            var r = BoundsIn(c, window);
            if (r.Bottom <= view.Top || r.Top >= view.Bottom) continue;
            if (r.Bottom <= barRect.Top || r.Top >= barRect.Bottom) continue;
            if (r.Right > barRect.Left + 0.01)
            {
                string text = c is TextBlock tb ? tb.Text ?? "" : c is Button b ? b.Content as string ?? "" : "";
                hits.Add($"{c.GetType().Name} '{text}' right={r.Right:0.#} scrollbar left={barRect.Left:0.#}");
            }
        }
        return hits;
    }

    private static bool IsTagControl(Control c) =>
        (c is Button b && b.Content is string s && (s == "Remove" || s == "Undo" || s == "Add tag" || s == "Add story tag"))
        || (c is TextBlock t && t.Name == "TagHint");

    [Fact, Trait("Category", "Core")]
    public void Tags_tab_buttons_and_hint_stay_left_of_the_scrollbar_at_the_default_size()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = new MainWindow { Width = 1080, Height = 680 };
            window.Show();
            Pump();
            typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { StoryTagsCheck });
            Pump();
            var list = window.FindControl<ComboBox>("CharacterList")!;
            var items = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
            list.SelectedItem = items.Single(c => c.StoryTags.Any(id => TagCatalog.GameName(id) == "REALLY_WYLL"));
            Pump();
            window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("TagsTab");
            Pump();
            var scroll = window.FindControl<ScrollViewer>("TagsScroll")!;
            scroll.ScrollToHome();
            Pump();
            var problems = Under(window, scroll, IsTagControl).Select(s => "top: " + s).ToList();
            Assert.Contains(scroll.GetVisualDescendants().OfType<Button>(), b => (b.Content as string) == "Remove");

            // Scroll down so the tag list and its Remove buttons fill the view, and mark one removal so an Undo shows.
            var petpal = TagCatalog.Resolve("PETPAL").Id;
            var remove = window.FindControl<StackPanel>("TagPanel")!.GetVisualDescendants().OfType<Button>()
                .First(b => (b.Tag as string)?.Equals(petpal, StringComparison.OrdinalIgnoreCase) == true && (b.Content as string) == "Remove");
            remove.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump();
            scroll.Offset = new Vector(0, 120);
            Pump();
            Assert.Contains(scroll.GetVisualDescendants().OfType<Button>(), b => (b.Content as string) == "Undo" && b.IsEffectivelyVisible);
            problems.AddRange(Under(window, scroll, IsTagControl).Select(s => "tag list: " + s));

            scroll.ScrollToEnd();
            Pump();
            problems.AddRange(Under(window, scroll, IsTagControl).Select(s => "bottom: " + s));
            window.Close();
            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Other_scrollable_tabs_keep_their_content_left_of_the_scrollbar_at_the_default_size()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = new MainWindow { Width = 1080, Height = 680 };
            window.Show();
            Pump();
            typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { StoryTagsCheck });
            Pump();
            var problems = new List<string>();
            foreach (var (tab, scrollName) in new[] { ("CharacterTab", "CharacterScroll"), ("FeatsTab", "FeatsScroll"), ("PartyTab", "PartyScroll"), ("RepairTab", "RepairScroll") })
            {
                window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>(tab);
                Pump();
                var scroll = window.FindControl<ScrollViewer>(scrollName)!;
                foreach (bool end in new[] { false, true })
                {
                    if (end) scroll.ScrollToEnd(); else scroll.ScrollToHome();
                    Pump();
                    foreach (var sv in new[] { scroll }.Concat(scroll.GetVisualDescendants().OfType<ScrollViewer>()))
                    {
                        if (VerticalBar(sv) == null) continue;
                        problems.AddRange(Under(window, sv, c => c is Button || c is TextBox || c is ComboBox || c is CheckBox || (c is TextBlock t && t.TextWrapping != Avalonia.Media.TextWrapping.NoWrap) || (c is Border bd && bd.BorderThickness.Left > 0))
                            .Select(s => $"{tab}{(end ? " bottom" : "")} {sv.Name ?? "inner"}: " + s));
                    }
                }
            }
            window.Close();
            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        });
    }
}
