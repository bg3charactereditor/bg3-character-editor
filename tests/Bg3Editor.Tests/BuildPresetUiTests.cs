using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>The Build drop-down on the Character tab and its preview window (headless, own process).</summary>
public class BuildPresetUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static bool _started;

    private static void Pump()
    {
        for (int i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    [Fact, Trait("Category", "Core")]
    public void Build_dropdown_lists_98_builds_by_starting_class_and_queues_the_chosen_build_only_after_confirming()
    {
        var dir = BuildPresetTests.RefDir();
        if (dir == null) return;
        if (!_started) { HeadlessTestApp.BuildAvaloniaApp().SetupWithoutStarting(); _started = true; }
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { Path.Combine(dir, "Ref Base L1.lsv") });
        Pump();
        var list = window.FindControl<ComboBox>("CharacterList")!;
        var gale = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().First(c => c.DisplayName == "Gale");
        list.SelectedItem = gale;
        Pump();

        var box = window.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "BuildPresetBox");
        var items = box.Items.OfType<ComboBoxItem>().ToList();
        var headers = items.Where(i => i.Tag is not BuildPreset).ToList();
        var builds = items.Where(i => i.Tag is BuildPreset).ToList();
        Assert.Equal(12, headers.Count(h => !h.IsEnabled));
        Assert.Equal(98, builds.Count);
        Assert.Equal(BuildPresetCatalog.Groups().SelectMany(g => g.Builds).Select(b => b.Id), builds.Select(i => ((BuildPreset)i.Tag!).Id));

        box.SelectedItem = builds.First(i => ((BuildPreset)i.Tag!).Id == "wizard-necromancer");
        Pump();
        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "BuildPresetPreviewButton");
        Assert.True(button.IsEnabled);
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        var dialog = window.OwnedWindows.OfType<BuildPresetWindow>().Single();
        Pump();
        // Nothing is queued while the preview is open.
        var levelUps = (Dictionary<string, List<LevelUpPick>>)typeof(MainWindow).GetField("_pendingLevelUps", All)!.GetValue(window)!;
        Assert.False(levelUps.TryGetValue(gale.EntityId, out var none) && none.Count > 0);

        var to12 = dialog.GetVisualDescendants().OfType<CheckBox>().First(c => (c.Content?.ToString() ?? "").Contains("Level up to 12"));
        to12.IsChecked = true;
        Pump();
        Assert.Equal(11, dialog.Plan.LevelUps.Count);
        Assert.True(dialog.Plan.AppliesFully);

        var result = dialog.BuildResult();
        dialog.Close();
        Pump();
        // A build whose guide leaves picks out: they are filled with suggestions.
        box.SelectedItem = builds.First(i => ((BuildPreset)i.Tag!).Id == "wizard-evocation-pure");
        Pump();
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        dialog = window.OwnedWindows.OfType<BuildPresetWindow>().Single();
        Pump();
        to12 = dialog.GetVisualDescendants().OfType<CheckBox>().First(c => (c.Content?.ToString() ?? "").Contains("Level up to 12"));
        to12.IsChecked = true;
        Pump();
        // The picks the guide leaves out are filled with suggestions, each with a small "suggested" tag and a drop-down of legal options.
        Assert.NotEmpty(dialog.Plan.Suggestions);
        var tags = dialog.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "BuildSuggestedTag").ToList();
        Assert.Equal(dialog.Plan.Suggestions.Count, tags.Count);
        Assert.All(tags, t => Assert.Equal("suggested", t.Text));
        var choice = dialog.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "BuildSuggestionChoice" && c.Items.Count > 1);
        string key = (string)choice.Tag!;
        var current = dialog.Plan.Suggestions.Single(s => s.Key == key).Chosen;
        var other = choice.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag! != current);
        choice.SelectedItem = other;
        Pump();
        var changed = dialog.Plan.Suggestions.Single(s => s.Key == key);
        Assert.Equal((string)other.Tag!, changed.Chosen);
        Assert.True(changed.Overridden);
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "BuildSuggestedTag" && t.Text == "your choice");
        Assert.Equal(11, dialog.Plan.LevelUps.Count);
        Assert.True(dialog.Plan.AppliesFully);
        // Confirming queues the changed pick.
        var result2 = dialog.BuildResult();
        dialog.Close();
        Pump();
        Assert.Equal(11, result2.LevelUps.Count);
        typeof(MainWindow).GetMethod("ApplyBuildPresetResult", All)!.Invoke(window, new object[] { gale, result });
        Pump();
        Assert.Equal(11, levelUps[gale.EntityId].Count);
        Assert.Equal(result.LevelUps.Select(p => p.ClassId), levelUps[gale.EntityId].Select(p => p.ClassId));
        window.Close();
    }

    [Fact, Trait("Category", "Core")]
    public void Unticking_the_background_replans_the_skill_picks_for_the_kept_background()
    {
        var dir = BuildPresetTests.RefDir();
        if (dir == null) return;
        if (!_started) { HeadlessTestApp.BuildAvaloniaApp().SetupWithoutStarting(); _started = true; }
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { Path.Combine(dir, "Ref Base L1.lsv") });
        Pump();
        var list = window.FindControl<ComboBox>("CharacterList")!;
        var gale = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().First(c => c.DisplayName == "Gale");
        list.SelectedItem = gale;
        Pump();
        var box = window.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "BuildPresetBox");
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => i.Tag is BuildPreset p && p.Id == "wizard-divination");
        Pump();
        window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "BuildPresetPreviewButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        var dialog = window.OwnedWindows.OfType<BuildPresetWindow>().Single();
        Pump();
        Assert.NotNull(dialog.Plan.NewBackgroundId);
        var withBackground = dialog.Plan.SkillChanges.ToList();
        var bgBox = dialog.GetVisualDescendants().OfType<CheckBox>().First(c => c.Name == "BuildBackgroundOption");
        bgBox.IsChecked = false;
        Pump();
        var result = dialog.BuildResult();
        Assert.Null(result.NewBackgroundId);
        // The skill picks now match a plan made for the background Gale keeps.
        var loaded = new SaveService().Load(Path.Combine(dir, "Ref Base L1.lsv"));
        var m = loaded.Characters.First(c => c.DisplayName == "Gale");
        var kept = BuildPlanner.Plan(BuildPresetCatalog.Find("wizard-divination")!, m, LevelUpWriter.ReadState(loaded.CharacterData!, m.EntityIndex), null, new BuildPlanOptions { KeepBackground = true });
        Assert.Equal(kept.SkillChanges, dialog.Plan.SkillChanges);
        Assert.NotEqual(withBackground, dialog.Plan.SkillChanges);
        bgBox.IsChecked = true;
        Pump();
        Assert.Equal(withBackground, dialog.Plan.SkillChanges);
        dialog.Close();
        window.Close();
    }
}
