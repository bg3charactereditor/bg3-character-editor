using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>v1.3 merge: the Skills tab follows a background queued on the Character tab.</summary>
public class V130MergeUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string TavBv = "/tmp/bg3-test-saves/tav-bv821/tav-bv821.lsv";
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

    private static string[] Row(MainWindow window, string skill)
    {
        var panel = window.FindControl<StackPanel>("SkillTablePanel")!;
        foreach (var grid in panel.Children.OfType<Grid>())
        {
            var cells = grid.Children.OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
            if (cells.Length == 4 && cells[0] == skill) return cells;
        }
        throw new Xunit.Sdk.XunitException("No Skills row for " + skill);
    }

    [Fact, Trait("Category", "Core")]
    public void Skills_tab_shows_the_queued_backgrounds_locked_skills()
    {
        Assert.True(File.Exists(TavBv), "Sample save missing: " + TavBv);
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = new MainWindow { Width = 1080, Height = 680 };
            window.Show();
            Pump();
            typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { TavBv });
            Pump();
            var list = window.FindControl<ComboBox>("CharacterList")!;
            var items = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
            list.SelectedItem = items.Single(c => c.DisplayName == "Tav Test");
            Pump();

            var hint = window.FindControl<TextBlock>("SkillHint")!;
            Assert.Contains("Background: Sage", hint.Text);
            Assert.Contains("Sage background", Row(window, "Arcana")[3]);

            window.FindControl<ComboBox>("BackgroundBox")!.SelectedItem = "Acolyte";
            Pump();
            Assert.Contains("Sage → Acolyte", hint.Text);
            var religion = Row(window, "Religion");
            Assert.StartsWith("🔒", religion[3]);
            Assert.Contains("Acolyte background (new)", religion[3]);
            Assert.DoesNotContain("Sage background", Row(window, "Arcana")[3]);

            window.FindControl<ComboBox>("BackgroundBox")!.SelectedItem = "Sage";
            Pump();
            Assert.Contains("Background: Sage.", hint.Text);
            Assert.Contains("Sage background", Row(window, "Arcana")[3]);
            window.Close();
        });
    }
}
