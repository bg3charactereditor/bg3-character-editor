using System.Text.Json;

namespace Bg3Editor.Core;

/// <summary>
/// Base-game items that can be listed and added when Baldur's Gate 3 is not
/// installed. Display names are the localized in-game names. When the game is
/// installed, verified built-in items that the live list skipped, including
/// working quest and story items, are merged in by template.
/// </summary>
public static class BuiltInItemCatalog
{
    private static readonly Lazy<List<CatalogItem>> Items = new(Load);
    private static readonly Lazy<HashSet<string>> Preferred = new(LoadPreferred);

    private static HashSet<string> LoadPreferred()
    {
        var assembly = typeof(BuiltInItemCatalog).Assembly;
        string resource = assembly.GetManifestResourceNames()
            .First(name => name.EndsWith("BuiltInItemCatalog.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new SaveFormatException("The built-in item catalog could not be read.");
        var rows = JsonSerializer.Deserialize<List<BuiltInItemRow>>(stream)
            ?? throw new SaveFormatException("The built-in item catalog is empty.");
        return rows.Where(row => row.Preferred && !string.IsNullOrWhiteSpace(row.Template))
            .Select(row => row.Template)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<CatalogItem> All => Items.Value;

    /// <summary>
    /// Templates that v1.0.0 used when an item was requested by its stats name.
    /// Many templates share one stats name, such as gold piles and charcoal
    /// piles, so a stats-only request keeps resolving to the same template.
    /// </summary>
    public static IReadOnlySet<string> PreferredTemplates => Preferred.Value;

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
                Rarity = row.Rarity ?? "",
                Slot = row.Slot ?? "",
                StatsType = row.StatsType ?? "",
                Icon = row.Icon ?? "",
                ProficiencyGroup = row.ProficiencyGroup ?? "",
                ItemUseType = row.ItemUseType ?? "",
                ObjectCategory = row.ObjectCategory ?? "",
                ItemGroup = row.ItemGroup ?? "",
                Shield = row.Shield ?? "",
                ArmorType = row.ArmorType ?? "",
                InventoryType = row.InventoryType,
                ContainerAutoAddOnPickup = row.ContainerAutoAddOnPickup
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
        public string? Rarity { get; set; }
        public string? ProficiencyGroup { get; set; }
        public string? ItemUseType { get; set; }
        public string? ObjectCategory { get; set; }
        public string? ItemGroup { get; set; }
        public string? Shield { get; set; }
        public string? ArmorType { get; set; }
        public bool InventoryType { get; set; }
        public bool ContainerAutoAddOnPickup { get; set; }
        public bool Quest { get; set; }
        public bool Preferred { get; set; }
    }
}
