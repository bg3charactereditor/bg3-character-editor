using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>"Equip it for me" in the Build gear sets window, and the carried/equipped label.</summary>
public class EquipOptionUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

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
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { EquipFixtures.Source });
        Pump();
        var list = window.FindControl<ComboBox>("CharacterList")!;
        var items = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
        list.SelectedItem = items.First(c => c.DisplayName == character);
        Pump();
        window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("InventoryTab");
        Pump();
        return window;
    }

    private static GearSetsWindow OpenLateFighter(MainWindow window)
    {
        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "GearSetsButton");
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        var dialog = window.OwnedWindows.OfType<GearSetsWindow>().Single();
        Pump();
        var list = dialog.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "GearBuildList");
        list.SelectedItem = list.Items.OfType<ListBoxItem>().First(i => i.Tag is GearBuild b && b.Id == "fighter-two-handed");
        Pump();
        dialog.GetVisualDescendants().OfType<RadioButton>().First(r => r.Name == "GearStageLate").IsChecked = true;
        Pump();
        return dialog;
    }

    private static T Named<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static string Texts(Panel panel) => string.Join("\n", panel.Children.OfType<TextBlock>().Select(t => t.Text));

    [Fact, Trait("Category", "Core")]
    public void Option_is_off_by_default_and_nothing_is_equipped()
    {
        var window = Open("Lae'zel");
        var dialog = OpenLateFighter(window);
        var box = Named<CheckBox>(dialog, "GearEquipOption");
        Assert.Equal("Equip it for me", box.Content);
        Assert.False(box.IsChecked);
        Assert.Empty(Named<StackPanel>(dialog, "GearEquipPreview").Children);
        Assert.Contains("Nothing is equipped automatically", Named<TextBlock>(dialog, "GearStatus").Text);
        Named<Button>(dialog, "GearAddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        var pending = (Dictionary<string, List<ItemAddition>>)typeof(MainWindow).GetField("_pendingAdds", All)!.GetValue(window)!;
        var laezel = (PartyMember)window.FindControl<ComboBox>("CharacterList")!.SelectedItem!;
        Assert.All(pending[laezel.EntityId], a => Assert.Equal("", a.EquipGearSlot));
        dialog.Close();
        window.Close();
    }

    [Fact, Trait("Category", "Core")]
    public void Ticking_the_option_shows_a_per_slot_preview_and_queues_the_slots()
    {
        var window = Open("Lae'zel");
        var dialog = OpenLateFighter(window);
        Named<CheckBox>(dialog, "GearEquipOption").IsChecked = true;
        Pump();
        string preview = Texts(Named<StackPanel>(dialog, "GearEquipPreview"));
        Assert.Contains("Only one set can be worn", preview);
        Assert.Contains("Helmet: puts on Helldusk Helmet; takes off Sarevok's Horned Helmet (goes to Lae'zel's bags)", preview);
        Assert.Contains("Ring 1: puts on Ring of Protection; takes off Risky Ring", preview);
        Assert.Contains("6 will be equipped", Named<TextBlock>(dialog, "GearStatus").Text);
        Named<Button>(dialog, "GearAddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        var pending = (Dictionary<string, List<ItemAddition>>)typeof(MainWindow).GetField("_pendingAdds", All)!.GetValue(window)!;
        var laezel = (PartyMember)window.FindControl<ComboBox>("CharacterList")!.SelectedItem!;
        var adds = pending[laezel.EntityId];
        Assert.Equal(6, adds.Count(a => a.EquipGearSlot.Length > 0));
        Assert.All(adds, a => Assert.StartsWith("Will be equipped", a.EquipNote));
        window.Close();
    }

    [Fact, Trait("Category", "Core")]
    public void Proficiency_warning_names_the_character_and_item_and_asks_for_a_second_press()
    {
        var window = Open("Astarion");
        var dialog = OpenLateFighter(window);
        Named<CheckBox>(dialog, "GearEquipOption").IsChecked = true;
        Pump();
        var warnings = dialog.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "GearEquipWarning").Select(t => t.Text!).ToList();
        Assert.Contains(warnings, w => w.Contains("Astarion") && w.Contains("Boots of Persistence"));
        var add = Named<Button>(dialog, "GearAddButton");
        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.Contains("Press Add again", Named<TextBlock>(dialog, "GearStatus").Text);
        Assert.True(dialog.IsVisible);
        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.NotNull(dialog.Result);
        Assert.True(dialog.Result!.EquipWarnings.Count > 0);
        window.Close();
    }

    [Fact, Trait("Category", "Core")]
    public void A_second_equipped_set_replaces_the_first_choice()
    {
        var window = Open("Lae'zel");
        var laezel = (PartyMember)window.FindControl<ComboBox>("CharacterList")!.SelectedItem!;
        var apply = typeof(MainWindow).GetMethod("ApplyGearSetsResult", All)!;
        apply.Invoke(window, new object[] { laezel, new GearSetsResult { Equip = true, Additions = { new ItemAddition { Stats = "WPN_Dagger", Template = "t1", DisplayName = "Dagger", Amount = 1, EquipGearSlot = "meleeMain" } } } });
        apply.Invoke(window, new object[] { laezel, new GearSetsResult { Equip = true, Additions = { new ItemAddition { Stats = "WPN_Longsword", Template = "t2", DisplayName = "Longsword", Amount = 1, EquipGearSlot = "meleeMain" } } } });
        var pending = (Dictionary<string, List<ItemAddition>>)typeof(MainWindow).GetField("_pendingAdds", All)!.GetValue(window)!;
        var adds = pending[laezel.EntityId];
        Assert.Equal("", adds[0].EquipGearSlot);
        Assert.Contains("Bags only", adds[0].EquipNote);
        Assert.Equal("meleeMain", adds[1].EquipGearSlot);
        window.Close();
    }

    [Fact, Trait("Category", "Core")]
    public void Carried_list_labels_by_real_placement()
    {
        var window = Open("Lae'zel");
        var rows = (List<string>)typeof(MainWindow).GetField("_carriedRows", All)!.GetValue(window)!;
        // v1.2.1: the carried list shows in-game names instead of prettified internal names.
        string sword = "Everburn Blade";
        Assert.Contains(sword + "  ·  carried", rows);
        Assert.DoesNotContain(sword + "  ·  equipped", rows);
        Assert.Contains("Helldusk Armour" + "  ·  equipped", rows);
        window.Close();
    }
}
