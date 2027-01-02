using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>1.3.0-dev racial: the Racial traits picker on the Feats &amp; Magic tab.</summary>
public class RacialTraitUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string BeforeAlert = "/tmp/alert-pair/before/before-alert.lsv";

    private static void Pump()
    {
        for (int i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Picker_groups_traits_by_race_adds_allowed_ones_and_explains_refusals()
    {
        Assert.True(File.Exists(BeforeAlert), "missing " + BeforeAlert);
        HeadlessTestApp.BuildAvaloniaApp().SetupWithoutStarting();
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { BeforeAlert });
        Pump();
        var list = window.FindControl<ComboBox>("CharacterList")!;
        var items = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
        list.SelectedItem = items.First(c => c.DisplayName == "Karlach");
        Pump();
        window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("FeatsTab");
        Pump();

        Assert.Contains("Karlach is Zariel Tiefling", window.FindControl<TextBlock>("RacialHint")!.Text);
        var groups = window.FindControl<ComboBox>("RacialGroupBox")!;
        Assert.Equal(RacialTraitCatalog.GroupOrder, ((IEnumerable<string>)groups.ItemsSource!).ToArray());
        var panel = window.FindControl<StackPanel>("RacialPanel")!;

        Button ButtonFor(string id) => panel.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Button>()).Single(b => (b.Tag as string) == id);
        List<string> Texts() => panel.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<StackPanel>()).SelectMany(s => s.Children.OfType<TextBlock>()).Select(t => t.Text ?? "").ToList();

        groups.SelectedItem = "Tiefling";
        Pump();
        Assert.False(ButtonFor("Tiefling_HellishResistance").IsEnabled);
        Assert.Contains(Texts(), t => t.Contains("already has Hellish Resistance from their race"));
        Assert.Contains(Texts(), t => t.Contains("Searing Smite (Zariel) (racial spell)"));

        groups.SelectedItem = "Dwarf";
        Pump();
        var add = ButtonFor("Dwarf_DwarvenResilience");
        Assert.True(add.IsEnabled);
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        var pending = (Dictionary<string, List<string>>)typeof(MainWindow).GetField("_pendingPassiveAdds", All)!.GetValue(window)!;
        var karlach = items.First(c => c.DisplayName == "Karlach");
        Assert.Contains("Dwarf_DwarvenResilience", pending[karlach.EntityId]);
        Assert.Equal("Queued", ButtonFor("Dwarf_DwarvenResilience").Content);
        var passives = window.FindControl<StackPanel>("PassivePanel")!;
        Assert.Contains(passives.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>()), t => t.Text == "Dwarven Resilience (racial trait) will be added.");

        // Undo takes it off the queue again.
        var undo = passives.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Button>()).Single(b => (b.Tag as string) == "Dwarf_DwarvenResilience");
        undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.DoesNotContain("Dwarf_DwarvenResilience", pending[karlach.EntityId]);
        Assert.True(ButtonFor("Dwarf_DwarvenResilience").IsEnabled);
        window.Close();
    }

    [Fact, Trait("Category", "Core")]
    public void Saving_racial_traits_asks_for_confirmation_first()
    {
        string dir = Path.GetDirectoryName(typeof(RacialTraitUiTests).Assembly.Location)!;
        string? code = null;
        for (int i = 0; i < 10 && code == null; i++)
        {
            string candidate = Path.Combine(dir, "src", "Bg3Editor.App", "MainWindow.axaml.cs");
            if (File.Exists(candidate)) code = File.ReadAllText(candidate);
            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }
        Assert.NotNull(code);
        Assert.Contains("new ConfirmStoryTagsWindow(racialWarnings, \"Racial traits\"", code!, StringComparison.Ordinal);
        Assert.Contains("edit.ConfirmRacialTraits = true", code!, StringComparison.Ordinal);
    }
}
