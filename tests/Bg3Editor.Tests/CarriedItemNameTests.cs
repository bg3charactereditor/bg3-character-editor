using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// The Inventory tab's "Equipped and carried items" list and "Item counts" rows showed the
/// prettified internal stats name ("Potion Healing", "Camp Body Gale") in v1.2.0 and in the
/// first v1.2.1 build, because they never looked the item up in the item catalog.
/// </summary>
public class CarriedItemNameTests
{
    [Theory, Trait("Category", "Core")]
    [InlineData("efcb70b7-868b-4214-968a-e23f6ad586bc", "OBJ_Backpack_CampSupplies", "Camp Supply Sack")]
    [InlineData("b7543ff4-5010-4c01-9bcd-4da1047aebfc", "OBJ_Bag_AlchemyPouch", "Alchemy Pouch")]
    [InlineData("c56bbf29-2315-415e-a488-fada851828ea", "ARM_Camp_Body_Gale", "Gale's Austere Clothes")]
    [InlineData("398e7328-ce90-4c02-94a2-93341fac499a", "OBJ_Camp_Pack", "Supply Pack")]
    [InlineData("cb28ea7d-2838-43e7-a807-11277c44facb", "ARM_Camp_Shoes_Gale", "Tasteful Boots")]
    [InlineData("6807bb1d-6ede-432f-93dd-f5dc7c7a8ece", "OBJ_Potion_Healing", "Potion of Healing")]
    [InlineData("c1c3e4fb-d68c-4e10-afdc-d4550238d50e", "OBJ_Scroll_Revivify", "Scroll of Revivify")]
    [InlineData("bc82f909-ade5-4ada-9b94-cec7ca1d4a68", "MAG_Infernal_Metal_Boots", "Helldusk Boots")]
    public void Built_in_names_replace_the_prettified_internal_name(string template, string stats, string expected)
    {
        Assert.Equal(expected, CarriedItemNames.BuiltIn.Resolve(template, stats));
    }

    [Fact, Trait("Category", "Core")]
    public void Unknown_template_falls_back_to_the_prettified_stats_name()
    {
        Assert.Equal("Potion Healing", ItemCatalog.Friendly("OBJ_Potion_Healing"));
        Assert.Equal("MOD Some Mod Item", CarriedItemNames.BuiltIn.Resolve("11111111-2222-3333-4444-555555555555", "MOD_Some_Mod_Item"));
        Assert.Equal("Potion Healing Unknown Variant", CarriedItemNames.BuiltIn.Resolve("", "OBJ_Potion_Healing_Unknown_Variant"));
    }

    [Fact, Trait("Category", "Core")]
    public void Shared_stats_name_without_a_template_is_not_guessed()
    {
        // Many different camp shoes share ARM_Camp_Shoes, so without a template the old name stays.
        Assert.Equal("Camp Shoes", CarriedItemNames.BuiltIn.Resolve(null, "ARM_Camp_Shoes"));
        // OBJ_Potion_Healing is "Potion of Healing" for most templates but plain "Potion" for one.
        Assert.Equal("Potion Healing", CarriedItemNames.BuiltIn.Resolve(null, "OBJ_Potion_Healing"));
        // A stats name with exactly one in-game name can be used without a template.
        Assert.Equal("Alchemy Pouch", CarriedItemNames.BuiltIn.Resolve(null, "OBJ_Bag_AlchemyPouch"));
    }

    [Fact, Trait("Category", "Core")]
    public void Loaded_catalog_names_are_used_and_save_only_entries_are_ignored()
    {
        var catalog = new ItemCatalog();
        catalog.Items.Add(new CatalogItem { Stats = "MOD_Thing", Template = "aaaaaaaa-0000-0000-0000-000000000001", DisplayName = "Shiny Mod Thing", Stackable = false, FromGame = true });
        catalog.Items.Add(new CatalogItem { Stats = "OBJ_Potion_Healing", Template = "bbbbbbbb-0000-0000-0000-000000000002", DisplayName = "Potion Healing", Stackable = true, FromGame = false });
        var names = CarriedItemNames.FromCatalog(catalog);
        Assert.Equal("Shiny Mod Thing", names.Resolve("aaaaaaaa-0000-0000-0000-000000000001", "MOD_Thing"));
        Assert.Equal("Potion Healing", names.Resolve("bbbbbbbb-0000-0000-0000-000000000002", "OBJ_Potion_Healing"));
        Assert.Equal("Potion of Healing", names.Resolve("6807bb1d-6ede-432f-93dd-f5dc7c7a8ece", "OBJ_Potion_Healing"));
    }

    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static bool _started;

    private static void Pump()
    {
        for (int i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Inventory_tab_shows_in_game_names_for_carried_items_and_item_counts()
    {
        string save = EquipFixtures.Source;
        if (!File.Exists(save)) return;
        if (!_started)
        {
            HeadlessTestApp.BuildAvaloniaApp().SetupWithoutStarting();
            _started = true;
        }
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { save });
        Pump();
        var list = window.FindControl<ComboBox>("CharacterList")!;
        var items = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
        list.SelectedItem = items.First(c => c.DisplayName == "Gale");
        Pump();
        window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("InventoryTab");
        Pump();

        var rows = (List<string>)typeof(MainWindow).GetField("_carriedRows", All)!.GetValue(window)!;
        Assert.Contains("Camp Supply Sack  ·  carried", rows);
        Assert.Contains("Alchemy Pouch  ·  carried", rows);
        Assert.Contains("Gale's Austere Clothes  ·  equipped", rows);
        Assert.Contains("Supply Pack  ·  carried", rows);
        Assert.Contains("Tasteful Boots  ·  equipped", rows);
        Assert.Contains("Potion of Healing  ·  carried", rows);
        Assert.Contains("Scroll of Revivify  ·  carried", rows);
        foreach (var old in new[] { "Backpack CampSupplies", "Bag AlchemyPouch", "Camp Body Gale", "Camp Pack", "Camp Shoes Gale", "Potion Healing  ", "Scroll Revivify" })
            Assert.DoesNotContain(rows, row => row.StartsWith(old, StringComparison.Ordinal));

        var counts = window.FindControl<StackPanel>("StackPanel")!.Children.OfType<Grid>()
            .SelectMany(g => g.Children.OfType<TextBlock>()).Select(t => t.Text ?? "").ToList();
        Assert.Contains("Potion of Healing", counts);
        Assert.DoesNotContain("Potion Healing", counts);
        window.Close();
    }
}
