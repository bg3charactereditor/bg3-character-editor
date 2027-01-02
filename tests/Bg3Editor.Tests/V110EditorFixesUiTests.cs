using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Bg3Editor.Tests.HeadlessTestApp))]

namespace Bg3Editor.Tests;

public static class HeadlessTestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Bg3Editor.App.App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

/// <summary>v1.1.0 fixes: version in the title, origin names, game-set tag notes, scrollbar clearance and Undo.</summary>
public class V110EditorFixesUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string StoryTagsCheck = "/tmp/bg3-test-saves/story-tags-check.lsv";
    private const string TavSave = "/tmp/forest/forest-3h19m.lsv";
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

    private static MainWindow Open(string save, string? character = null)
    {
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { save });
        Pump();
        if (character != null)
        {
            var list = window.FindControl<ComboBox>("CharacterList")!;
            var items = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
            list.SelectedItem = items.Single(c => c.DisplayName == character);
            Pump();
        }
        return window;
    }

    private static void Click(Button b) => b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    private static List<Button> TagButtons(MainWindow window) =>
        window.FindControl<StackPanel>("TagPanel")!.GetVisualDescendants().OfType<Button>().ToList();

    private static List<string> TagTexts(MainWindow window) =>
        window.FindControl<StackPanel>("TagPanel")!.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();

    private static List<string> PendingAdds(MainWindow window, string entity) =>
        ((Dictionary<string, List<string>>)typeof(MainWindow).GetField("_pendingTagAdds", All)!.GetValue(window)!).GetValueOrDefault(entity) ?? new List<string>();

    private static List<string> PendingRemoves(MainWindow window, string entity) =>
        ((Dictionary<string, List<string>>)typeof(MainWindow).GetField("_pendingTagRemoves", All)!.GetValue(window)!).GetValueOrDefault(entity) ?? new List<string>();

    private static string PendingSummary(MainWindow window) => window.FindControl<TextBlock>("PendingSummaryText")!.Text ?? "";

    private static PartyMember Selected(MainWindow window) => (PartyMember)window.FindControl<ComboBox>("CharacterList")!.SelectedItem!;

    [Fact, Trait("Category", "Core")]
    public void Title_header_and_assembly_version_agree()
    {
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = new MainWindow();
            window.Show();
            Pump();
            var v = typeof(MainWindow).Assembly.GetName().Version!;
            string expected = "Baldur's Gate 3 Character Editor v" + v.Major + "." + v.Minor + "." + v.Build;
            Assert.Equal(expected, window.Title);
            Assert.Equal(expected, window.FindControl<TextBlock>("HeaderTitleText")!.Text);
            Assert.Equal("1.3.0", v.Major + "." + v.Minor + "." + v.Build);
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void The_layout_does_not_hardcode_a_version()
    {
        string dir = AppContext.BaseDirectory;
        string? layout = null;
        for (int i = 0; i < 10 && layout == null; i++)
        {
            string candidate = Path.Combine(dir, "src", "Bg3Editor.App", "MainWindow.axaml");
            if (File.Exists(candidate)) layout = candidate;
            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }
        Assert.NotNull(layout);
        string axaml = File.ReadAllText(layout!);
        Assert.DoesNotContain("Character Editor v1.", axaml, StringComparison.Ordinal);
    }

    [Fact, Trait("Category", "Core")]
    public void Origin_Wyll_played_by_the_player_is_named_Wyll_and_the_old_name_still_matches()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        var loaded = new SaveService().Load(StoryTagsCheck);
        var wyll = loaded.Characters.Single(c => c.StoryTags.Any(id => TagCatalog.GameName(id) == "REALLY_WYLL"));
        Assert.Equal("Wyll", wyll.DisplayName);
        Assert.Equal("Party member", wyll.FallbackName);
        Assert.Equal("Human", wyll.Race);
        Assert.DoesNotContain(loaded.Characters, c => c.DisplayName == "Party member");
        foreach (var other in loaded.Characters.Where(c => c != wyll))
            Assert.Equal("", other.FallbackName);

        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = Open(StoryTagsCheck, "Wyll");
            window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("TagsTab");
            Pump();
            Assert.StartsWith("Editing tags for Wyll", window.FindControl<TextBlock>("TagsCharacterTitle")!.Text);
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Custom_characters_keep_their_own_names()
    {
        if (!File.Exists(TavSave)) return;
        var loaded = new SaveService().Load(TavSave);
        Assert.Contains(loaded.Characters, c => c.DisplayName == "Tav Test");
        Assert.All(loaded.Characters, c => Assert.Equal("", c.FallbackName));
        Assert.Equal(loaded.Characters.Count, loaded.Characters.Select(c => c.DisplayName).Distinct().Count());
    }

    [Fact, Trait("Category", "Core")]
    public void Command_line_character_matching_still_accepts_Party_member()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        string root = Path.Combine(Path.GetTempPath(), "bg3-v2fix-" + Guid.NewGuid().ToString("N"));
        string story = Path.Combine(root, "story");
        string folder = Path.Combine(story, "Wyll__Story Tags Check");
        Directory.CreateDirectory(folder);
        string copy = Path.Combine(folder, "Story Tags Check.lsv");
        File.Copy(StoryTagsCheck, copy);
        try
        {
            foreach (var name in new[] { "Party member", "Wyll" })
            {
                int code = CommandLine.Run(new[]
                {
                    "edit", "--save", copy, "--character", name, "--add-tag", "Faithwarden",
                    "--name", "cli " + name, "--story-folder", story, "--backup-folder", Path.Combine(root, "backups")
                });
                Assert.Equal(0, code);
                var written = Directory.GetFiles(story, "*.lsv", SearchOption.AllDirectories)
                    .Select(p => new SaveService().Load(p))
                    .FirstOrDefault(l => l.SaveName.Contains("cli " + name, StringComparison.Ordinal));
                Assert.NotNull(written);
                var wyll = written!.Characters.Single(c => c.DisplayName == "Wyll");
                Assert.Contains(wyll.StoryTags, id => id.Equals(TagCatalog.Resolve("Faithwarden").Id, StringComparison.OrdinalIgnoreCase));
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Tags_the_editor_cannot_add_carry_the_game_set_note_and_addable_tags_do_not()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = Open(StoryTagsCheck, "Wyll");
            var member = Selected(window);
            var texts = TagTexts(window);
            int notAddable = member.StoryTags.Count(id => TagCatalog.FindAddable(id) == null);
            int addable = member.StoryTags.Count - notAddable;
            Assert.True(notAddable > 0);
            Assert.Equal(notAddable, texts.Count(t => t == MainWindow.GameSetNote));
            Assert.Equal("Set by the game itself; removing it can break things", MainWindow.GameSetNote);
            // Each note sits under its own tag row.
            foreach (var id in member.StoryTags.Where(id => TagCatalog.FindAddable(id) == null))
            {
                var button = TagButtons(window).Single(b => (b.Tag as string) == id);
                var row = (Grid)button.Parent!;
                var notes = row.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
                Assert.Contains(MainWindow.GameSetNote, notes);
            }
            foreach (var id in member.StoryTags.Where(id => TagCatalog.FindAddable(id) != null))
            {
                var button = TagButtons(window).Single(b => (b.Tag as string) == id);
                var row = (Grid)button.Parent!;
                Assert.DoesNotContain(MainWindow.GameSetNote, row.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            }
            _ = addable;
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Each_tag_shows_one_note_and_origin_and_background_notes_warn_about_removal()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = Open(StoryTagsCheck, "Wyll");
            var member = Selected(window);
            int origin = 0, background = 0;
            foreach (var id in member.StoryTags)
            {
                var button = TagButtons(window).Single(b => string.Equals(b.Tag as string, id, StringComparison.OrdinalIgnoreCase));
                var row = (Grid)button.Parent!;
                var lines = row.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
                var notes = lines.Where(t => t.StartsWith("Set by the game", StringComparison.Ordinal)).ToList();
                Assert.True(notes.Count <= 1, TagCatalog.Display(id) + " shows " + notes.Count + " notes");
                string? game = TagCatalog.GameName(id);
                if (game != null && game.StartsWith("REALLY_", StringComparison.Ordinal) && TagCatalog.Display(id).StartsWith("Origin:", StringComparison.Ordinal))
                {
                    origin++;
                    Assert.Equal(new[] { "Set by the game at the start from this character's origin; removing it can break things." }, notes);
                }
                else if (TagCatalog.Display(id).StartsWith("Background:", StringComparison.Ordinal) || game == "ACOLYTE")
                {
                    background++;
                    Assert.Equal(new[] { "Set by the game at the start from this character's background; removing it can break things." }, notes);
                }
                else if (TagCatalog.FindAddable(id) == null)
                    Assert.Equal(new[] { MainWindow.GameSetNote }, notes);
                else
                    Assert.Empty(notes);
            }
            Assert.Equal(1, origin);
            Assert.Equal(1, background);
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Undo_takes_back_a_pending_addition()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = Open(StoryTagsCheck, "Wyll");
            var member = Selected(window);
            var safe = window.FindControl<ComboBox>("SafeTagBox")!;
            window.FindControl<TabControl>("EditorPanel")!.SelectedItem = window.FindControl<TabItem>("TagsTab");
            Pump();
            safe.SelectedIndex = 0;
            Pump();
            Click(window.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string) == "Add tag"));
            Pump();
            Assert.Single(PendingAdds(window, member.EntityId));
            Assert.Contains(TagTexts(window), t => t.Contains("will be added"));
            Click(TagButtons(window).Single(b => (b.Content as string) == "Undo"));
            Pump();
            Assert.Empty(PendingAdds(window, member.EntityId));
            Assert.DoesNotContain(TagTexts(window), t => t.Contains("will be added"));
            Assert.Equal("No pending changes.", PendingSummary(window));
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Undo_takes_back_a_pending_removal()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = Open(StoryTagsCheck, "Wyll");
            var member = Selected(window);
            string petpal = TagCatalog.Resolve("PETPAL").Id;
            var remove = TagButtons(window).Single(b => (b.Content as string) == "Remove" && string.Equals(b.Tag as string, petpal, StringComparison.OrdinalIgnoreCase));
            Click(remove);
            Pump();
            Assert.Single(PendingRemoves(window, member.EntityId));
            Assert.Contains(TagTexts(window), t => t.Contains("will be removed"));
            Click(TagButtons(window).Single(b => (b.Content as string) == "Undo"));
            Pump();
            Assert.Empty(PendingRemoves(window, member.EntityId));
            Assert.DoesNotContain(TagTexts(window), t => t.Contains("will be removed"));
            Assert.Equal("No pending changes.", PendingSummary(window));
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Undo_takes_back_the_removal_of_a_tag_the_game_added()
    {
        if (!File.Exists(StoryTagsCheck)) return;
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = Open(StoryTagsCheck, "Wyll");
            var member = Selected(window);
            string? playable = member.StoryTags.FirstOrDefault(id => TagCatalog.GameName(id) == "PLAYABLE");
            Assert.NotNull(playable);
            Assert.Null(TagCatalog.FindAddable(playable!));
            var remove = TagButtons(window).Single(b => (b.Content as string) == "Remove" && string.Equals(b.Tag as string, playable, StringComparison.OrdinalIgnoreCase));
            Click(remove);
            Pump();
            Assert.Single(PendingRemoves(window, member.EntityId));
            var undo = TagButtons(window).Single(b => (b.Content as string) == "Undo");
            Assert.Equal(playable, undo.Tag as string, ignoreCase: true);
            Click(undo);
            Pump();
            Assert.Empty(PendingRemoves(window, member.EntityId));
            Assert.DoesNotContain(TagTexts(window), t => t.Contains("will be removed"));
            Assert.Equal("No pending changes.", PendingSummary(window));
            // The tag is still listed with Remove.
            Assert.Contains(TagButtons(window), b => (b.Content as string) == "Remove" && string.Equals(b.Tag as string, playable, StringComparison.OrdinalIgnoreCase));
            window.Close();
        });
    }
}
