using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>
/// Quick inventory filters. These labels only group the item list on screen.
/// </summary>
public static class ItemCategory
{
    public static readonly string[] Chips =
    [
        "All", "Weapons", "Armour", "Jewelry", "Supplies", "Scrolls", "Bags", "Other"
    ];

    public static string FilterKey(string chip) => chip switch
    {
        "Jewelry" => "Accessories",
        "Supplies" => "Consumables",
        "Bags" => "Containers",
        _ => chip
    };

    public static bool Matches(CatalogItem item, string? category)
    {
        if (string.IsNullOrWhiteSpace(category) || category.Equals("All", StringComparison.OrdinalIgnoreCase))
            return true;
        return Group(item).Equals(category, StringComparison.OrdinalIgnoreCase);
    }

    public static string Group(CatalogItem item)
    {
        string kind = ItemKind.Of(item);
        if (kind.StartsWith("weapon", StringComparison.OrdinalIgnoreCase)) return "Weapons";
        if (kind is "shield" or "cloak" or "helmet" or "gloves" or "boots" or "clothing"
            || kind.StartsWith("armor", StringComparison.OrdinalIgnoreCase))
            return "Armour";
        if (kind is "ring" or "amulet") return "Accessories";
        if (kind is "scroll") return "Scrolls";
        if (kind is "potion" or "consumable" or "food" or "camp" or "arrow" or "grenade" or "gold")
            return "Consumables";
        if (kind is "container" or "backpack" or "pouch" or "camp-sack" or "keychain" or "bag" or "sack")
            return "Containers";
        return "Other";
    }
}
