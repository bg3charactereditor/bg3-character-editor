using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class V37UiTests
{
    [Fact, Trait("Category", "Core")]
    public void Window_clamp_keeps_the_default_size_inside_common_screens()
    {
        AssertFits(1366, 728, 1);
        AssertFits(1920, 1040, 1.25);
        AssertFits(1920, 1040, 1.5);
        AssertFits(2560, 1520, 2);
    }

    [Fact, Trait("Category", "Core")]
    public void Window_clamp_recenters_when_the_saved_position_is_off_screen()
    {
        var screen = WindowPlacement.FromPixels(0, 0, 1366, 728, 1);
        var saved = new WindowBounds
        {
            Width = 1400,
            Height = 900,
            X = 4000,
            Y = 3000,
            HasPosition = true
        };
        Assert.False(WindowPlacement.Intersects(saved, screen));
        saved.HasPosition = false;
        var clamped = WindowPlacement.Clamp(saved, screen);
        Assert.True(clamped.Width <= screen.Width - WindowPlacement.Margin * 2 + 0.01);
        Assert.True(clamped.Height <= screen.Height - WindowPlacement.Margin * 2 + 0.01);
        Assert.True(clamped.X >= screen.X + WindowPlacement.Margin - 0.01);
        Assert.True(clamped.Y >= screen.Y + WindowPlacement.Margin - 0.01);
        Assert.True(clamped.X + clamped.Width <= screen.X + screen.Width - WindowPlacement.Margin + 0.01);
        Assert.True(clamped.Y + clamped.Height <= screen.Y + screen.Height - WindowPlacement.Margin + 0.01);
        Assert.True(clamped.MinWidth <= clamped.Width);
        Assert.True(clamped.MinHeight <= clamped.Height);
    }

    [Fact, Trait("Category", "Core")]
    public void Ui_settings_round_trip_theme_and_bounds()
    {
        string path = Path.Combine(Path.GetTempPath(), "bg3-ui-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new UiSettings
            {
                Width = 1000,
                Height = 640,
                X = 24,
                Y = 36,
                HasPosition = true,
                IsMaximized = false,
                Theme = "Dark"
            };
            settings.Save(path);
            var loaded = UiSettings.Load(path);
            Assert.Equal(1000, loaded.Width);
            Assert.Equal(640, loaded.Height);
            Assert.Equal(24, loaded.X);
            Assert.Equal(36, loaded.Y);
            Assert.True(loaded.HasPosition);
            Assert.Equal("Dark", loaded.Theme);
            Assert.Equal("Light", UiSettings.ToggleTheme(loaded.Theme));
            Assert.Equal("Dark", UiSettings.ToggleTheme("Light"));
            Assert.Equal("Light", UiSettings.NormalizeTheme("nope"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Missing_ui_settings_fall_back_to_the_compact_defaults()
    {
        var loaded = UiSettings.Load(Path.Combine(Path.GetTempPath(), "missing-bg3-ui-" + Guid.NewGuid().ToString("N") + ".json"));
        Assert.Equal(WindowPlacement.DefaultWidth, loaded.Width);
        Assert.Equal(WindowPlacement.DefaultHeight, loaded.Height);
        Assert.Equal("Light", loaded.Theme);
        Assert.False(loaded.HasPosition);
    }

    [Fact, Trait("Category", "Core")]
    public void Item_category_chips_group_weapons_and_scrolls()
    {
        var sword = new CatalogItem { Stats = "WPN_Longsword", Template = "t", DisplayName = "Longsword", Stackable = false, FromGame = true, StatsType = "Weapon" };
        var scroll = new CatalogItem { Stats = "SCR_Fireball", Template = "t", DisplayName = "Scroll of Fireball", Stackable = true, FromGame = true, ItemUseType = "Scroll" };
        Assert.Equal("Weapons", ItemCategory.Group(sword));
        Assert.Equal("Scrolls", ItemCategory.Group(scroll));
        Assert.True(ItemCategory.Matches(sword, "All"));
        Assert.False(ItemCategory.Matches(sword, "Scrolls"));
        Assert.Equal("Accessories", ItemCategory.FilterKey("Jewelry"));
        Assert.Equal("Consumables", ItemCategory.FilterKey("Supplies"));
        Assert.Equal("Containers", ItemCategory.FilterKey("Bags"));
        Assert.Equal("FAIL", EditorUiText.RepairPill(RepairSeverity.Error));
        Assert.Equal(2, EditorUiText.PendingCount(new[] { "Tav", "1 item add(s)" }));
    }

    [Fact, Trait("Category", "Core")]
    public void Dropped_catalog_templates_are_excluded_from_search_and_adding()
    {
        string[] dropped =
        [
            "11ae855e-c30b-4cb1-b1c7-9f71d9252f5d",
            "82d1c904-861b-4c76-8df6-2643b46dbb81",
            "fb08eef6-f6a0-454e-ab14-c1470f3ba18d",
            "5557cbf6-ce24-48de-beed-3be1a77e1c82",
            "e292c502-b116-4a46-a232-dd53f7838f6f",
            "d31af642-ae35-4f22-b7a6-100f3048be33",
            "f746397f-c489-4121-8499-40017981e290",
            "25fea821-5ec1-4052-bd6c-60c249e72a79",
            "db1675d9-5147-4201-b243-a9ee9540cbb8",
            "8cc1c07f-398c-42fb-9cdf-76ef052bdaa6",
            "2f900203-cbe9-4b6c-8d63-1a9a873a13ff",
            "5ffe11b1-4949-47cd-ab49-80053db261f9",
            "1fd5d25c-806e-44ea-9f52-20df63a44e98",
            "10b6acda-aa4e-46b1-aa9a-e45ab914a28d"
        ];
        Assert.Equal(14, dropped.Length);
        foreach (string template in dropped)
        {
            var item = new CatalogItem
            {
                Stats = "OBJ_GenericLootItem",
                Template = template,
                DisplayName = "Dropped item",
                Stackable = false,
                FromGame = true
            };
            Assert.True(ItemCatalogFilter.IsExcluded(item));
            Assert.Throws<SaveFormatException>(() => ItemCatalogFilter.RefuseIfExcluded(item));
        }

        string? game = Directory.Exists("/tmp/v33-catalog-game") ? "/tmp/v33-catalog-game" : GameInstall.Find();
        if (game != null)
        {
            var catalog = GameItemCatalog.Read(game);
            foreach (string template in dropped)
                Assert.DoesNotContain(catalog, item => item.Template.Equals(template, StringComparison.OrdinalIgnoreCase));
        }

        string axaml = File.ReadAllText(FindLayout());
        Assert.DoesNotContain("InventoryTab\" HorizontalContentAlignment", axaml, StringComparison.Ordinal);
        // 1.3.0-dev skills adds the Skills tab (7 tab headers).
        Assert.Equal(7, axaml.Split("Classes=\"tabHeader\"", StringSplitOptions.None).Length - 1);
    }

    private static string FindLayout()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10; i++)
        {
            string candidate = Path.Combine(dir, "src", "Bg3Editor.App", "MainWindow.axaml");
            if (File.Exists(candidate)) return candidate;
            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }
        throw new FileNotFoundException("MainWindow.axaml");
    }

    private static void AssertFits(double pixelWidth, double pixelHeight, double scaling)
    {
        var screen = WindowPlacement.FromPixels(0, 0, pixelWidth, pixelHeight, scaling);
        var clamped = WindowPlacement.Clamp(new WindowBounds(), screen);
        Assert.Equal(Math.Min(WindowPlacement.DefaultWidth, screen.Width - WindowPlacement.Margin * 2), clamped.Width, 3);
        Assert.True(clamped.Height <= screen.Height - WindowPlacement.Margin * 2 + 0.01);
        Assert.True(clamped.Width <= screen.Width - WindowPlacement.Margin * 2 + 0.01);
        Assert.True(clamped.Y + clamped.Height <= screen.Height - WindowPlacement.Margin + 0.01);
        Assert.True(clamped.MinHeight <= clamped.Height);
        Assert.True(clamped.MinWidth <= clamped.Width);
    }
}
