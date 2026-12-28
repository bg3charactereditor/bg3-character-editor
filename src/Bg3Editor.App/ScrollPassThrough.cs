using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Bg3Editor.App;

/// <summary>
/// When a nested list is already at its top or bottom, send the mouse wheel to the outer tab scroller.
/// </summary>
public static class ScrollPassThrough
{
    public static void Attach(Window window)
    {
        window.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) => OnWheel(window, e), Avalonia.Interactivity.RoutingStrategies.Bubble);
    }

    private static void OnWheel(Window window, PointerWheelEventArgs e)
    {
        if (e.Handled || e.Delta.Y == 0) return;
        var source = e.Source as Visual;
        var inner = FindScrollViewer(source);
        if (inner == null) return;
        var outer = FindOuterScrollViewer(inner);
        if (outer == null || ReferenceEquals(inner, outer)) return;
        if (CanScroll(inner, e.Delta.Y)) return;

        double next = outer.Offset.Y - e.Delta.Y * 48;
        double max = Math.Max(0, outer.Extent.Height - outer.Viewport.Height);
        if (next < 0) next = 0;
        if (next > max) next = max;
        if (Math.Abs(next - outer.Offset.Y) < 0.5) return;
        outer.Offset = outer.Offset.WithY(next);
        e.Handled = true;
    }

    private static bool CanScroll(ScrollViewer viewer, double deltaY)
    {
        if (viewer.Extent.Height <= viewer.Viewport.Height + 0.5) return false;
        if (deltaY > 0) return viewer.Offset.Y > 0.5;
        return viewer.Offset.Y + viewer.Viewport.Height < viewer.Extent.Height - 0.5;
    }

    private static ScrollViewer? FindScrollViewer(Visual? source)
    {
        for (Visual? current = source; current != null; current = current.GetVisualParent())
        {
            if (current is ScrollViewer viewer) return viewer;
        }
        return null;
    }

    private static ScrollViewer? FindOuterScrollViewer(ScrollViewer inner)
    {
        for (Visual? current = inner.GetVisualParent(); current != null; current = current.GetVisualParent())
        {
            if (current is ScrollViewer viewer) return viewer;
        }
        return null;
    }
}
