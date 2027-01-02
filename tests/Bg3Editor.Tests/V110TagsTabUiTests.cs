using Bg3Editor.App;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>v1.1.0: the Tags tab layout (own tab, fixed warning, separate safe and story lists, search, removal).</summary>
public class V110TagsTabUiTests
{
    private static string Layout()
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

    private static string TabBlock(string axaml, string name)
    {
        int start = axaml.IndexOf("<TabItem x:Name=\"" + name + "\">", StringComparison.Ordinal);
        Assert.True(start >= 0, name + " is missing");
        int end = axaml.IndexOf("</TabItem>", start, StringComparison.Ordinal);
        return axaml[start..end];
    }

    [Fact, Trait("Category", "Core")]
    public void Tags_have_their_own_tab_and_are_no_longer_on_the_feats_tab()
    {
        string axaml = File.ReadAllText(Layout());
        Assert.Contains("Text=\"Tags\"", TabBlock(axaml, "TagsTab"), StringComparison.Ordinal);
        Assert.DoesNotContain("Character tags", TabBlock(axaml, "FeatsTab"), StringComparison.Ordinal);
        Assert.DoesNotContain("StoryTagBox", TabBlock(axaml, "FeatsTab"), StringComparison.Ordinal);
        // 1.3.0-dev skills adds the Skills tab (7 tabs).
        Assert.Equal(7, axaml.Split("<TabItem x:Name=", StringSplitOptions.None).Length - 1);
    }

    [Fact, Trait("Category", "Core")]
    public void The_tags_tab_warning_is_always_shown_and_cannot_be_dismissed()
    {
        string tab = TabBlock(File.ReadAllText(Layout()), "TagsTab");
        Assert.Contains("x:Name=\"TagsWarningBanner\"", tab, StringComparison.Ordinal);
        Assert.Contains("DockPanel.Dock=\"Top\" x:Name=\"TagsWarningBanner\"", tab, StringComparison.Ordinal);
        Assert.Contains("Tags change how conversations, companions and quests treat a character. Some can break or skip quest content. Tags do not give class features, change looks or complete quests. The editor saves a new copy, so keep your original save. Not every tag has been tried in the game.", tab, StringComparison.Ordinal);
        int banner = tab.IndexOf("TagsWarningBanner", StringComparison.Ordinal);
        int bannerEnd = tab.IndexOf("</Border>", banner, StringComparison.Ordinal);
        Assert.DoesNotContain("IsVisible=\"False\"", tab[banner..bannerEnd], StringComparison.Ordinal);
        Assert.DoesNotContain("<Button", tab[banner..bannerEnd], StringComparison.Ordinal);
        Assert.DoesNotContain("<CheckBox", tab[banner..bannerEnd], StringComparison.Ordinal);
    }

    [Fact, Trait("Category", "Core")]
    public void The_tags_tab_names_the_character_and_keeps_safe_and_story_tags_apart_with_search()
    {
        string tab = TabBlock(File.ReadAllText(Layout()), "TagsTab");
        Assert.Contains("x:Name=\"TagsCharacterTitle\"", tab, StringComparison.Ordinal);
        Assert.Contains("Tags this character has now", tab, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"SafeTagBox\"", tab, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"StoryTagBox\"", tab, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"StoryTagSearchBox\"", tab, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"StoryTagWarningBox\"", tab, StringComparison.Ordinal);
        Assert.True(tab.IndexOf("SafeTagBox", StringComparison.Ordinal) < tab.IndexOf("StoryTagBox", StringComparison.Ordinal));
        Assert.Equal(271, TagCatalog.Story.Length);
        Assert.Equal(2, TagCatalog.Addable.Length);
    }

    [Fact, Trait("Category", "Core")]
    public void Current_tags_offer_remove_and_undo_and_story_changes_still_ask_for_confirmation()
    {
        string dir = Path.GetDirectoryName(Layout())!;
        string code = File.ReadAllText(Path.Combine(dir, "MainWindow.axaml.cs"));
        Assert.Contains("Content = \"Remove\", Tag = id", code, StringComparison.Ordinal);
        Assert.Contains("OnUndoTagRemoval", code, StringComparison.Ordinal);
        Assert.Contains("OnUndoTagAddition", code, StringComparison.Ordinal);
        Assert.Contains("new ConfirmStoryTagsWindow(storyWarnings)", code, StringComparison.Ordinal);
        Assert.Contains("Editing tags for ", code, StringComparison.Ordinal);
        string confirm = File.ReadAllText(Path.Combine(dir, "ConfirmStoryTagsWindow.cs"));
        Assert.Contains("Save anyway", confirm, StringComparison.Ordinal);
    }
}
