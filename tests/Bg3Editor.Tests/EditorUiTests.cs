using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class EditorUiTests
{
    [Fact, Trait("Category", "Core")]
    public void The_header_health_label_reports_a_healthy_header_and_a_repair()
    {
        Assert.Equal("No save open", EditorUiText.HeaderHealth(null));
        Assert.Equal("Header looks healthy", EditorUiText.HeaderHealth(new SaveHeaderState()));
        var overflow = new SaveHeaderState { TimeStamp = SaveHeader.OverflowSeconds };
        Assert.Equal("Header needs repair: playtime overflowed", EditorUiText.HeaderHealth(overflow));
        var mismatch = new SaveHeaderState();
        mismatch.Issues.Add(new HeaderIssue("Playtime", "meta.lsf TimeStamp and Journal CurrentGameTime do not match.", false));
        Assert.Equal("Header needs repair", EditorUiText.HeaderHealth(mismatch));
    }

    [Fact, Trait("Category", "Core")]
    public void The_pending_summary_lists_each_unwritten_change()
    {
        Assert.Equal("No pending changes.", EditorUiText.PendingSummary(Array.Empty<string>()));
        Assert.Equal("Pending: Astarion · 2 item add(s)", EditorUiText.PendingSummary(new[] { "Astarion", "2 item add(s)" }));
        Assert.Contains("BG3 Editor Backups", EditorUiText.BackupNote, StringComparison.Ordinal);
    }

    [Fact, Trait("Category", "Core")]
    public void The_window_keeps_the_repair_tab_and_the_persistent_bars()
    {
        string axaml = File.ReadAllText(FindLayout());
        Assert.Contains("Text=\"Character\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"Inventory\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"Feats &amp; Magic\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"Party &amp; Save\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"Repair (Beta)\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Width=\"1080\" Height=\"680\"", axaml, StringComparison.Ordinal);
        Assert.Contains("MinWidth=\"900\" MinHeight=\"560\"", axaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ThemeToggleButton\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Run save health check", axaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"SaveList\"", axaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"CharacterList\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"Reload\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"Browse...\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"Save Edited Copy\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"Reset pending changes\"", axaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"PendingSummaryText\"", axaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"HeaderHealthText\"", axaml, StringComparison.Ordinal);
        Assert.Contains("Read-only. Known spells are shown and are not rewritten.", axaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Add spell", axaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove spell", axaml, StringComparison.Ordinal);
        Assert.Contains("Add selected items", axaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Open a save...", axaml, StringComparison.Ordinal);
    }

    private static string FindLayout()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10; i++)
        {
            string candidate = Path.Combine(dir, "src", "Bg3Editor.App", "MainWindow.axaml");
            if (File.Exists(candidate)) return candidate;
            if (File.Exists(Path.Combine(dir, "Bg3CharacterEditor.sln")))
            {
                string fromRoot = Path.Combine(dir, "src", "Bg3Editor.App", "MainWindow.axaml");
                if (File.Exists(fromRoot)) return fromRoot;
            }
            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }
        throw new FileNotFoundException("MainWindow.axaml");
    }
}
