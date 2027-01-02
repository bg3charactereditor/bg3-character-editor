using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>1.3.0-dev: the Background card on the Character tab.</summary>
public class BackgroundChangeUiTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string TavBv = "/tmp/bg3-test-saves/tav-bv821/tav-bv821.lsv";
    private static readonly string Honour = TestData.P("release-v1.2.0-work/stress/infolders/honour/honour.lsv");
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

    private static MainWindow Open(string save, string character)
    {
        var window = new MainWindow { Width = 1080, Height = 680 };
        window.Show();
        Pump();
        typeof(MainWindow).GetMethod("OpenSave", All)!.Invoke(window, new object[] { save });
        Pump();
        var list = window.FindControl<ComboBox>("CharacterList")!;
        var items = ((System.Collections.IEnumerable)list.ItemsSource!).Cast<PartyMember>().ToList();
        list.SelectedItem = items.Single(c => c.DisplayName == character);
        Pump();
        return window;
    }

    [Fact, Trait("Category", "Core")]
    public void Custom_character_shows_background_and_queues_a_change()
    {
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = Open(TavBv, "Tav Test");
            var box = window.FindControl<ComboBox>("BackgroundBox")!;
            Assert.True(box.IsEnabled);
            var names = ((System.Collections.IEnumerable)box.ItemsSource!).Cast<string>().ToList();
            Assert.Equal(11, names.Count);
            Assert.DoesNotContain("Haunted One", names);
            Assert.Equal("Sage", box.SelectedItem);
            Assert.Contains("Sage (skills: Arcana and History)", window.FindControl<TextBlock>("BackgroundCurrentText")!.Text);
            Assert.False(window.FindControl<Avalonia.Controls.Shapes.Ellipse>("CharacterPendingDot")!.IsVisible);

            box.SelectedItem = "Acolyte";
            Pump();
            Assert.True(window.FindControl<Avalonia.Controls.Shapes.Ellipse>("CharacterPendingDot")!.IsVisible);
            Assert.True((bool)typeof(MainWindow).GetMethod("TryKeepChanges", All)!.Invoke(window, null)!);
            var pending = (Dictionary<string, CharacterEdit>)typeof(MainWindow).GetField("_pending", All)!.GetValue(window)!;
            var edit = Assert.Single(pending.Values);
            Assert.Equal(BackgroundCatalog.Find("Acolyte")!.Id, edit.NewBackground);
            Assert.False(edit.ConfirmBackgroundChange);
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Dark_urge_background_cannot_be_changed()
    {
        if (!File.Exists(Honour)) return;
        var urge = new SaveService().Load(Honour).Characters.First(c => c.BackgroundRole == BackgroundRole.DarkUrge);
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = Open(Honour, urge.DisplayName);
            var box = window.FindControl<ComboBox>("BackgroundBox")!;
            Assert.False(box.IsEnabled);
            Assert.Contains("Dark Urge", window.FindControl<TextBlock>("BackgroundHint")!.Text);
            window.Close();
        });
    }

    [Fact, Trait("Category", "Core")]
    public void Origin_character_gets_an_origin_note_and_saving_asks_for_confirmation()
    {
        Start();
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = Open(TavBv, "Gale");
            Assert.True(window.FindControl<ComboBox>("BackgroundBox")!.IsEnabled);
            Assert.Contains("origin character", window.FindControl<TextBlock>("BackgroundHint")!.Text);
            window.Close();
        });
        string dir = AppContext.BaseDirectory;
        string? code = null;
        for (int i = 0; i < 10 && code == null; i++)
        {
            string candidate = Path.Combine(dir, "src", "Bg3Editor.App", "MainWindow.axaml.cs");
            if (File.Exists(candidate)) code = File.ReadAllText(candidate);
            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }
        Assert.NotNull(code);
        Assert.Contains("new ConfirmStoryTagsWindow(backgroundWarnings, \"Change background\"", code!, StringComparison.Ordinal);
        Assert.Contains("edit.ConfirmBackgroundChange = true", code!, StringComparison.Ordinal);
    }
}
