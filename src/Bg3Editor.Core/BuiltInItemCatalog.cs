using System.Text.Json;

namespace Bg3Editor.Core;

/// <summary>
/// Base-game items that can be listed and added when Baldur's Gate 3 is not
/// installed. Names and templates come from verified editor records. A game
/// install still supplies the full live catalog when it is available.
/// </summary>
public static class BuiltInItemCatalog
{
    private static readonly Lazy<List<CatalogItem>> Items = new(Load);

    public static IReadOnlyList<CatalogItem> All => Items.Value;

    private static List<CatalogItem> Load()
    {
        var assembly = typeof(BuiltInItemCatalog).Assembly;
        string resource = assembly.GetManifestResourceNames()
            .First(name => name.EndsWith("BuiltInItemCatalog.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new SaveFormatException("The built-in item catalog could not be read.");
        var rows = JsonSerializer.Deserialize<List<BuiltInItemRow>>(stream)
            ?? throw new SaveFormatException("The built-in item catalog is empty.");

        var items = new List<CatalogItem>();
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Template) || string.IsNullOrWhiteSpace(row.Stats))
                continue;
            var item = new CatalogItem
            {
                Stats = row.Stats,
                Template = row.Template,
                DisplayName = string.IsNullOrWhiteSpace(row.DisplayName) ? ItemCatalog.Friendly(row.Stats) : row.DisplayName,
                Stackable = row.Stackable,
                FromGame = true,
                Slot = row.Slot ?? "",
                StatsType = row.StatsType ?? "",
                Icon = row.Icon ?? ""
            };
            if (ItemCatalogFilter.IsExcluded(item))
                continue;
            items.Add(item);
        }
        return items;
    }

    private sealed class BuiltInItemRow
    {
        public string Template { get; set; } = "";
        public string Stats { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public bool Stackable { get; set; }
        public string? Icon { get; set; }
        public string? Slot { get; set; }
        public string? StatsType { get; set; }
    }
}
