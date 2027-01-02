using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Bg3Editor.App;

/// <summary>Asks before saving when a story tag (one that can affect quests) is added or removed. Returns true only for "Save anyway".</summary>
public sealed class ConfirmStoryTagsWindow : Window
{
    public ConfirmStoryTagsWindow(IReadOnlyList<string> warnings)
        : this(warnings, "Story tags can affect quests",
            "These tag changes can change quests, companions or dialogue. The editor writes only the tag; it does not set the matching quest flags. Your original save is never changed.")
    {
    }

    /// <summary>The same Save anyway / Cancel confirmation with its own title and opening line.</summary>
    public ConfirmStoryTagsWindow(IReadOnlyList<string> warnings, string title, string intro)
    {
        Name = title == "Proficiency warning" ? "ConfirmProficiencyWindow" : title == "Change background" ? "ConfirmBackgroundWindow" : title == "Racial traits" ? "ConfirmRacialTraitsWindow" : title == "Level-up choices" ? "ConfirmLevelUpWindow" : "ConfirmStoryTagsWindow";
        Title = title;
        Width = 640;
        Height = 460;
        MinWidth = 420;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = true;
        var list = new StackPanel { Spacing = 8 };
        list.Children.Add(Text(intro, FontWeight.SemiBold));
        foreach (var warning in warnings)
            list.Children.Add(Text("• " + warning, FontWeight.Normal));
        var scroller = new ScrollViewer { Content = list, Padding = new Thickness(0, 0, 14, 0) };
        var save = new Button { Content = "Save anyway", Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => Close(true);
        var cancel = new Button { Content = "Cancel", IsDefault = true, IsCancel = true };
        cancel.Click += (_, _) => Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(scroller);
        Content = root;
    }

    private static TextBlock Text(string text, FontWeight weight)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = weight };
        block[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PrimaryTextBrush");
        return block;
    }
}
