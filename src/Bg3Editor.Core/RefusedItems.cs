namespace Bg3Editor.Core;

/// <summary>
/// v1.0.2: plain-English reasons for items a save left out, and the text the
/// refused-item popup shows and copies.
/// </summary>
public static class RefusedItems
{
    public const string ToolReason = "Tool-type items aren't supported yet.";
    public const string NeedsDonorReason = "This item type needs a matching item already in your inventory to copy from.";
    public const string ShapeReason = "Its game data doesn't match the items of the same type in your save, so it couldn't be copied safely.";
    public const string FactoryReason = "Its item record doesn't match the other items with the same stats in your save, so it couldn't be copied safely.";
    public const string UnverifiedReason = "This item hasn't been verified in a game-made save yet.";
    public const string ExcludedReason = "This item is left out on purpose because it is known to break saves or quests.";
    public const string NotInLibraryReason = "This item isn't one the editor can add. It isn't in the item library, or it is left out on purpose.";
    public const string AmountReason = "The amount isn't valid for this item.";
    public const string GenericReason = "The editor's safety checks refused this item, so it was left out to keep your save safe.";

    /// <summary>Turns a check message into a short plain-English reason.</summary>
    /// <summary>
    /// The add checks were written for a save that refuses as a whole, so their
    /// messages end with "so the save was not kept". In v1.0.2 only the item is
    /// skipped, so the copied detail says that instead.
    /// </summary>
    public static string SkipDetail(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "";
        string text = message.Trim();
        foreach (var tail in new[] { ", so the save was not kept.", " so the save was not kept.", " The save was not kept." })
        {
            if (text.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
                return text[..^tail.Length].TrimEnd(',', ' ') + ". The item was skipped and the rest of the save was kept.";
        }
        return text;
    }

    public static string Explain(string message)
    {
        string m = message ?? "";
        bool Has(string text) => m.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("real tool") || Has("tool library record")) return ToolReason;
        if (Has("same factory record") || Has("same factory sections")) return FactoryReason;
        if (Has("does not match a carried item") || Has("does not match a real item") || Has("does not match the library record")
            || Has("copied from a different kind") || Has("copied from gold") || Has("flags from a different kind") || Has("script variables from a different kind"))
            return ShapeReason;
        if (Has("This save has no real") || Has("can be used as a pattern") || Has("can be reshaped") || Has("no real container"))
            return NeedsDonorReason;
        if (Has("not verified in a game-made save")) return UnverifiedReason;
        if (Has("left out") || Has("excluded") || Has("breaks")) return ExcludedReason;
        if (Has("not an item this editor can add")) return NotInLibraryReason;
        if (Has("amount must be") || Has("count must be")) return AmountReason;
        return GenericReason;
    }

    /// <summary>Merges identical refusals of the same item into one row.</summary>
    public static List<SkippedItem> Merge(IEnumerable<SkippedItem> items)
    {
        var rows = new List<SkippedItem>();
        foreach (var group in items.GroupBy(i => (i.Template.ToLowerInvariant(), i.Stats, i.DisplayName, i.CharacterName, i.Detail)))
        {
            var first = group.First();
            rows.Add(new SkippedItem
            {
                DisplayName = first.DisplayName,
                Template = first.Template,
                Stats = first.Stats,
                CharacterName = first.CharacterName,
                Count = group.Sum(i => i.Count),
                Reason = first.Reason,
                Detail = first.Detail
            });
        }
        return rows;
    }

    /// <summary>
    /// The in-game display name for an item: the name the item list showed,
    /// then the built-in library name, then a spaced stats name.
    /// </summary>
    public static string DisplayNameFor(string displayName, string template, string stats)
    {
        if (!string.IsNullOrWhiteSpace(displayName) && !displayName.Equals(stats, StringComparison.OrdinalIgnoreCase))
            return displayName;
        if (!string.IsNullOrWhiteSpace(template))
        {
            var builtIn = BuiltInItemCatalog.All.FirstOrDefault(i => i.Template.Equals(template, StringComparison.OrdinalIgnoreCase));
            if (builtIn != null && !string.IsNullOrWhiteSpace(builtIn.DisplayName) && !builtIn.DisplayName.Equals(stats, StringComparison.OrdinalIgnoreCase))
                return builtIn.DisplayName;
        }
        return string.IsNullOrWhiteSpace(displayName) ? stats : displayName;
    }

    /// <summary>The popup heading, or null when nothing was skipped.</summary>
    public static string? Summary(ExportResult result)
    {
        if (result.SkippedItems.Count == 0) return null;
        int skipped = result.SkippedItems.Sum(i => i.Count);
        return $"{result.ItemsAdded:N0} of {result.ItemsRequested:N0} item(s) were added to \"{result.NewSaveName}\". "
            + $"{skipped:N0} item(s) were skipped to keep your save safe. Everything else in the edit was saved.";
    }

    /// <summary>One line per skipped item, for the popup list and the clipboard.</summary>
    public static IReadOnlyList<string> Lines(ExportResult result) =>
        result.SkippedItems.Select(Line).ToList();

    public static string Line(SkippedItem item)
    {
        string count = item.Count > 1 ? $" (x{item.Count})" : "";
        string who = string.IsNullOrWhiteSpace(item.CharacterName) ? "" : $" [{item.CharacterName}]";
        return $"{item.DisplayName}{count}{who}: {item.Reason}";
    }

    /// <summary>The text the Copy button puts on the clipboard.</summary>
    public static string ClipboardText(ExportResult result)
    {
        var lines = new List<string> { Summary(result) ?? "" , "" };
        foreach (var item in result.SkippedItems)
        {
            lines.Add(Line(item));
            lines.Add($"    Template {item.Template}, stats {item.Stats}. Check: {item.Detail}");
        }
        return string.Join(Environment.NewLine, lines);
    }
}
