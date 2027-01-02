using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Tests.V130MergeCrossFeatureTests;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.3 merged3: the Level-up choices section follows the Level typed on the Character tab in the same session
/// (as you type, when the box loses focus, and after "Keep these changes"), so a level can be taken without
/// saving an edited copy first. Uses a copy of the Ref 3 save (Wizard 2, Evocation).
/// </summary>
public class V130MergeLevelUpPendingLevelUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string RefCharacter = "Ref 1-Start";
    private static readonly object Gate = new();
    private static bool _started;

    internal static string RequireRef(int n)
    {
        var dir = Environment.GetEnvironmentVariable("BG3_LEVELUP_REFS");
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(dir)) names.Add(Path.Combine(dir, $"ref{n}", $"ref{n}.lsv"));
        names.Add($"/mnt/levelup-refsaves/ref{n}/ref{n}.lsv");
        names.Add(TestData.Root + $"/revisions/level-up-choices/refsaves/ref{n}/ref{n}.lsv");
        return names.FirstOrDefault(File.Exists) ?? throw new Xunit.Sdk.XunitException($"reference save {n} missing");
    }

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

    private static string PanelText(MainWindow window)
    {
        var panel = window.FindControl<StackPanel>("LevelUpPanel")!;
        return string.Join("\n", panel.GetLogicalDescendantsText());
    }

    private static T? Field<T>(MainWindow window, string name) where T : class => (T?)typeof(MainWindow).GetField(name, All)!.GetValue(window);

    private static MainWindow OpenRef3(string copy)
    {
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { copy });
        Pump();
        var list = window.FindControl<ComboBox>("CharacterList")!;
        var items = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
        list.SelectedItem = items.Single(c => c.DisplayName == RefCharacter);
        Pump();
        return window;
    }

    private static void ChooseFighterDuelling(MainWindow window)
    {
        var classBox = Field<ComboBox>(window, "_levelUpClassBox");
        Assert.NotNull(classBox);
        var names = ((System.Collections.IEnumerable)classBox!.ItemsSource!).Cast<string>().ToList();
        int fighter = names.FindIndex(n => n.StartsWith("Fighter 1", StringComparison.Ordinal));
        Assert.True(fighter >= 0, "Fighter 1 not offered: " + string.Join(", ", names));
        classBox.SelectedIndex = fighter;
        Pump();
        var option = Field<ComboBox>(window, "_levelUpOptionBox");
        Assert.NotNull(option);
        var styles = ((System.Collections.IEnumerable)option!.ItemsSource!).Cast<string>().ToList();
        int duel = styles.FindIndex(n => n.Contains("Duel", StringComparison.OrdinalIgnoreCase));
        Assert.True(duel >= 0, "No Duelling option: " + string.Join(", ", styles));
        option.SelectedIndex = duel;
        Pump();
        Assert.True(window.FindControl<Button>("LevelUpAddButton")!.IsEnabled);
    }

    [Fact, Trait("Category", "Core")]
    public void Typing_a_higher_level_unlocks_take_this_level_without_saving_first()
    {
        Start();
        using var dir = new TempDir();
        var copy = CopySave(dir, RequireRef(3), "Ref3 ui");
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = OpenRef3(copy);
            var add = window.FindControl<Button>("LevelUpAddButton")!;
            Assert.Contains("Level 3 is not offered yet", PanelText(window));
            Assert.DoesNotContain("raise Level above", PanelText(window));
            Assert.False(add.IsEnabled);

            // As you type: no Keep, no save.
            window.FindControl<TextBox>("XpBox")!.Text = "900";
            window.FindControl<TextBox>("LevelBox")!.Text = "3";
            Pump();
            Assert.DoesNotContain("is not offered yet", PanelText(window));
            ChooseFighterDuelling(window);
            typeof(MainWindow).GetMethod("OnLevelUpAdd", All)!.Invoke(window, new object?[] { null, new RoutedEventArgs() });
            Pump();
            Assert.True(PanelText(window).Contains("New level 3: Fighter (new class), fighting style Duel"),
                "status: " + window.FindControl<TextBlock>("StatusText")?.Text + " | panel: " + PanelText(window));
            Assert.DoesNotContain("Fighting Style Fighting Style", PanelText(window), StringComparison.OrdinalIgnoreCase);
            var pending = Field<Dictionary<string, CharacterEdit>>(window, "_pending")!;
            var edit = pending.Values.Single(e => e.LevelUps.Count > 0);
            Assert.Equal(3, edit.Level);
            Assert.Equal(900, edit.Experience);
            Assert.Equal("FightingStyle_Dueling", Assert.Single(Assert.Single(edit.LevelUps).Choices));

            // Lowering Level again puts the hint back (level 4 now needs Level 4).
            window.FindControl<TextBox>("LevelBox")!.Text = "3";
            Pump();
            Assert.Contains("Level 4 is not offered yet", PanelText(window));
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Keep_these_changes_and_lost_focus_refresh_the_level_up_section()
    {
        Start();
        using var dir = new TempDir();
        var copy = CopySave(dir, RequireRef(3), "Ref3 ui keep");
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = OpenRef3(copy);
            var levelBox = window.FindControl<TextBox>("LevelBox")!;
            // Simulate a redraw that missed the typing: clear the cached level, then check lost focus and Keep each redraw.
            typeof(MainWindow).GetField("_levelUpOffered", All)!.SetValue(window, 3);
            levelBox.Text = "3";
            Pump();
            Assert.Contains("Level 3 is not offered yet", PanelText(window));
            typeof(MainWindow).GetField("_levelUpOffered", All)!.SetValue(window, 2);
            levelBox.RaiseEvent(new RoutedEventArgs(Avalonia.Input.InputElement.LostFocusEvent));
            Pump();
            Assert.DoesNotContain("is not offered yet", PanelText(window));

            window.FindControl<TextBox>("XpBox")!.Text = "900";
            Pump();
            typeof(MainWindow).GetField("_levelUpOffered", All)!.SetValue(window, 3);
            var stale = window.FindControl<StackPanel>("LevelUpPanel")!;
            stale.Children.Clear();
            typeof(MainWindow).GetField("_levelUpClassBox", All)!.SetValue(window, null);
            Assert.Equal("", PanelText(window));
            typeof(MainWindow).GetMethod("OnKeepChanges", All)!.Invoke(window, new object?[] { null, new RoutedEventArgs() });
            Pump();
            Assert.DoesNotContain("is not offered yet", PanelText(window));
            Assert.Contains("Class for level 3:", PanelText(window));
            ChooseFighterDuelling(window);
            var pending = Field<Dictionary<string, CharacterEdit>>(window, "_pending")!;
            var edit = pending.Values.Single();
            Assert.Equal(3, edit.Level);
            Assert.Equal(900, edit.Experience);
            window.Close();
        });
    }
}

internal static class LogicalTextExtensions
{
    public static IEnumerable<string> GetLogicalDescendantsText(this Avalonia.LogicalTree.ILogical root)
    {
        foreach (var child in Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(root))
            if (child is TextBlock t && !string.IsNullOrEmpty(t.Text)) yield return t.Text!;
    }
}
