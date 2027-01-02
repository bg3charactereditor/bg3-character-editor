using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>Fixes after the first screenshot review: library list width, repeated notes, rarity text.</summary>
public class GearSetLayoutFixTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string Save = "/tmp/bg3-test-saves/tavtest.lsv";
    private static bool _started;

    private static void Pump()
    {
        for (int i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static MainWindow Open()
    {
        if (!_started)
        {
            HeadlessTestApp.BuildAvaloniaApp().SetupWithoutStarting();
            _started = true;
        }
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { Save });
        Pump();
        var list = window.FindControl<ComboBox>("CharacterList")!;
        list.SelectedItem = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().First(c => c.DisplayName == "Lae'zel");
        Pump();
        window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("InventoryTab");
        Pump();
        return window;
    }

    [Fact, Trait("Category", "Core")]
    public void The_item_library_list_keeps_its_full_width_and_items_can_be_selected_after_a_search()
    {
        var window = Open();
        var results = window.FindControl<ListBox>("ItemResults")!;
        var card = window.FindControl<Border>("LibraryCard")!;
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "GearSetsButton");

        // The list spans the library card, as it did before the button was added (it was squeezed to about 15 px).
        Assert.True(results.Bounds.Width >= card.Bounds.Width - 40,
            $"library list width {results.Bounds.Width}, card width {card.Bounds.Width}");
        Assert.True(results.Bounds.Width > 300, "library list width " + results.Bounds.Width);

        // The button sits on the header line and does not overlap the list.
        var header = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Item library");
        var headerPos = header.TranslatePoint(new Point(0, 0), window)!.Value;
        var buttonPos = button.TranslatePoint(new Point(0, 0), window)!.Value;
        Assert.True(buttonPos.X > headerPos.X, "button should be right of the header text");
        var cardRight = card.TranslatePoint(new Point(card.Bounds.Width, 0), window)!.Value.X;
        Assert.True(buttonPos.X + button.Bounds.Width >= cardRight - 30, "button should be right-aligned");
        Assert.True(buttonPos.Y < headerPos.Y + header.Bounds.Height + 6 && buttonPos.Y + button.Bounds.Height > headerPos.Y - 6, "button should be on the header line");
        var listPos = results.TranslatePoint(new Point(0, 0), window)!.Value;
        Assert.True(buttonPos.Y + button.Bounds.Height <= listPos.Y, "button should be above the list");

        var search = window.FindControl<TextBox>("ItemSearchBox")!;
        search.Text = "Helldusk Boots";
        for (int i = 0; i < 100 && results.ItemCount == 0; i++)
        {
            Pump();
            Thread.Sleep(50);
        }
        Assert.True(results.ItemCount > 0, "search should list results");
        results.SelectedIndex = 0;
        Pump();
        Assert.NotNull(results.SelectedItem);
        Assert.Contains("Helldusk Boots", results.SelectedItem!.ToString() ?? (results.SelectedItem as CatalogItem)?.DisplayName ?? "");
        window.Close();
        Pump();
    }

    [Fact, Trait("Category", "Core")]
    public void No_row_repeats_the_later_act_note_or_the_owned_note()
    {
        var window = Open();
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "GearSetsButton")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        var dialog = window.OwnedWindows.OfType<GearSetsWindow>().Single();
        Pump();
        var builds = dialog.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "GearBuildList");
        int rowsChecked = 0, laterRows = 0, ownedRows = 0;
        foreach (var id in new[] { "fighter-two-handed", "monk-open-hand", "wizard-evocation" })
        foreach (var stage in new[] { "GearStageEarly", "GearStageMid", "GearStageLate" })
        {
            builds.SelectedItem = builds.Items.OfType<ListBoxItem>().First(i => i.Tag is GearBuild b && b.Id == id);
            Pump();
            dialog.GetVisualDescendants().OfType<RadioButton>().First(r => r.Name == stage).IsChecked = true;
            Pump();
            var panel = dialog.GetVisualDescendants().OfType<StackPanel>().First(p => p.Name == "GearRowsPanel");
            foreach (var grid in panel.Children.OfType<Grid>())
            {
                var lines = grid.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text ?? "").ToList();
                rowsChecked++;
                int later = lines.Count(l => l.Contains("Normally found in Act", StringComparison.OrdinalIgnoreCase));
                int owned = lines.Count(l => l.Contains("Already has", StringComparison.OrdinalIgnoreCase));
                if (later > 0) laterRows++;
                if (owned > 0) ownedRows++;
                Assert.True(later <= 1, "later-act note repeated: " + string.Join(" | ", lines));
                Assert.True(owned <= 1, "owned note repeated: " + string.Join(" | ", lines));
                Assert.DoesNotContain(lines, l => l.Contains("VeryRare") || l.Contains("Very Rare"));
            }
        }
        Assert.True(rowsChecked > 50);
        Assert.True(laterRows > 0, "expected some later-act rows");
        Assert.True(ownedRows > 0, "expected some already-owned rows");
        dialog.Close();
        window.Close();
        Pump();
    }

    [Fact, Trait("Category", "Core")]
    public void Rarity_is_shown_as_words()
    {
        Assert.Equal("Very rare", GearPreviewBuilder.RarityDisplay("VeryRare"));
        Assert.Equal("Rare", GearPreviewBuilder.RarityDisplay("Rare"));
        Assert.Equal("Uncommon", GearPreviewBuilder.RarityDisplay("Uncommon"));
        Assert.Equal("Legendary", GearPreviewBuilder.RarityDisplay("Legendary"));
    }
}
