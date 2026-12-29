using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>
/// v1.0.2: shown after a save when one or more items were skipped. Lists each
/// skipped item by its in-game name with a plain reason, says how many items
/// were added, scrolls for long lists, and can copy the list.
/// </summary>
public sealed class RefusedItemsWindow : Window
{
    private readonly string _clipboardText;
    private readonly TextBlock _copied;

    public RefusedItemsWindow(ExportResult result)
    {
        Title = "Some items were skipped";
        Width = 640;
        Height = 480;
        MinWidth = 420;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = true;
        _clipboardText = RefusedItems.ClipboardText(result);

        var heading = new TextBlock
        {
            Text = RefusedItems.Summary(result) ?? "",
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        heading[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PrimaryTextBrush");

        var note = new TextBlock
        {
            Text = "These items were left out so the new save stays safe to load. Your original save was not changed.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        note[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PrimaryTextBrush");

        var list = new StackPanel { Spacing = 6 };
        foreach (var item in result.SkippedItems)
        {
            var row = new StackPanel { Spacing = 1 };
            var name = new TextBlock
            {
                Text = item.DisplayName + (item.Count > 1 ? $" (x{item.Count})" : "")
                    + (string.IsNullOrWhiteSpace(item.CharacterName) ? "" : $"  -  {item.CharacterName}"),
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            var reason = new TextBlock { Text = item.Reason, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0, 0, 0) };
            name[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PrimaryTextBrush");
            reason[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PrimaryTextBrush");
            row.Children.Add(name);
            row.Children.Add(reason);
            list.Children.Add(row);
        }
        var scroller = new ScrollViewer
        {
            Content = list,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 14, 0)
        };

        var copy = new Button { Content = "Copy to clipboard", Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += OnCopy;
        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true };
        close.Click += (_, _) => Close();
        _copied = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        _copied[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PrimaryTextBrush");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(_copied);
        buttons.Children.Add(copy);
        buttons.Children.Add(close);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(note, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(heading);
        root.Children.Add(note);
        root.Children.Add(buttons);
        root.Children.Add(scroller);
        Content = root;
        this[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("WindowBackgroundBrush");
    }

    /// <summary>The text the Copy button puts on the clipboard.</summary>
    public string ClipboardText => _clipboardText;

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard == null) return;
            await clipboard.SetTextAsync(_clipboardText);
            _copied.Text = "Copied.";
        }
        catch
        {
            _copied.Text = "Could not copy.";
        }
    }
}
