using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>1.3.0-dev skills: the Skills tab shows the sheet, locks fixed skills and queues a pick swap.</summary>
public class SkillsUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string Save = "/tmp/bg3-test-saves/bard-lastlight-late/bard-lastlight-late.lsv";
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

    private static List<string> Texts(Control panel) =>
        panel.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();

    [Fact, Trait("Category", "Core")]
    public void Skills_tab_shows_the_sheet_and_queues_a_pick_swap()
    {
        Assert.True(File.Exists(Save), "Test save missing: " + Save);
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = new MainWindow { Width = 1080, Height = 680 };
            window.Show();
            Pump();
            typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { Save });
            Pump();
            var list = window.FindControl<ComboBox>("CharacterList")!;
            var member = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().Single(c => c.DisplayName == "Shadowheart");
            list.SelectedItem = member;
            Pump();
            window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("SkillsTab");
            Pump();

            var table = window.FindControl<StackPanel>("SkillTablePanel")!;
            Assert.Equal(19, table.Children.Count); // header + 18 skills
            var texts = Texts(table);
            Assert.Contains(texts, t => t.StartsWith("🔒") && t.Contains("Acolyte"));
            Assert.Contains("Medicine", texts);

            var picks = window.FindControl<StackPanel>("SkillPickPanel")!;
            var combo = picks.GetVisualDescendants().OfType<ComboBox>().Single(c => (string?)c.Tag == "L1:P0:0");
            Assert.Equal("Medicine (as saved)", combo.SelectedItem!.ToString());
            var options = ((System.Collections.IEnumerable)combo.ItemsSource!).Cast<object>().Select(o => o.ToString()).ToList();
            Assert.Equal(new[] { "Medicine (as saved)", "History" }, options);
            combo.SelectedItem = ((System.Collections.IEnumerable)combo.ItemsSource!).Cast<object>().Single(o => o.ToString() == "History");
            Pump();

            var pending = (Dictionary<string, CharacterEdit>)typeof(MainWindow).GetField("_pending", All)!.GetValue(window)!;
            var change = Assert.Single(pending[member.EntityId].SkillChanges);
            Assert.Equal(("L1:P0:0", 8), (change.Key, change.NewSkill));
            Assert.Contains("skill change", window.FindControl<TextBlock>("PendingSummaryText")!.Text ?? "");
            Assert.True(window.FindControl<Avalonia.Controls.Shapes.Ellipse>("SkillsPendingDot")!.IsVisible);
            var check = Texts(window.FindControl<StackPanel>("SkillCheckPanel")!);
            Assert.Contains(check, t => t.Contains("Medicine becomes History"));
            Assert.Contains(check, t => t.Contains("Withers"));
            Assert.Contains(Texts(window.FindControl<StackPanel>("SkillTablePanel")!), t => t.Contains("(changed)"));

            var undo = window.FindControl<StackPanel>("SkillCheckPanel")!.GetVisualDescendants().OfType<Button>().Single();
            undo.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.False(pending.TryGetValue(member.EntityId, out var left) && left.SkillChanges.Count > 0);
            Assert.False(window.FindControl<Avalonia.Controls.Shapes.Ellipse>("SkillsPendingDot")!.IsVisible);
            window.Close();
        });
    }
}
