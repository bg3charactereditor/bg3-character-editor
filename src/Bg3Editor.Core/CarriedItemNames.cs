namespace Bg3Editor.Core;

/// <summary>
/// Display-only names for items a character already has (the "Equipped and carried items"
/// list and the "Item counts" rows on the Inventory tab). Those lists used to show the
/// prettified internal stats name, such as "Potion Healing" or "Camp Body Gale".
/// This looks the item's template up in the item catalog, which holds the in-game names,
/// and falls back to the prettified stats name when no real name is known.
/// Nothing here is written to a save.
/// </summary>
public sealed class CarriedItemNames
{
    private readonly Dictionary<string, string> _byTemplate = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _byStats = new(StringComparer.OrdinalIgnoreCase);

    private CarriedItemNames() { }

    /// <summary>Names from the built-in base-game library, used until the full item list is loaded.</summary>
    public static CarriedItemNames BuiltIn { get; } = Create(null);

    /// <summary>
    /// Names from a loaded item catalog (game files plus the built-in library), with the
    /// built-in library filling any gaps. Items that only came from the open save are skipped,
    /// because their catalog "name" is just the prettified internal name.
    /// </summary>
    public static CarriedItemNames FromCatalog(ItemCatalog? catalog) => catalog == null ? BuiltIn : Create(catalog);

    private static CarriedItemNames Create(ItemCatalog? catalog)
    {
        var names = new CarriedItemNames();
        var statsNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        void Add(string template, string stats, string display)
        {
            if (string.IsNullOrWhiteSpace(display)) return;
            string clean = display.Trim();
            if (!string.IsNullOrWhiteSpace(template))
                names._byTemplate.TryAdd(template.Trim(), clean);
            if (string.IsNullOrWhiteSpace(stats)) return;
            if (!statsNames.TryGetValue(stats, out var set))
                statsNames[stats] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(clean);
        }

        if (catalog != null)
            foreach (var item in catalog.Items)
                if (item.FromGame) Add(item.Template, item.Stats, item.DisplayName);
        foreach (var item in BuiltInItemCatalog.All)
            Add(item.Template, item.Stats, item.DisplayName);

        foreach (var pair in statsNames)
            names._byStats[pair.Key] = pair.Value.Count == 1 ? pair.Value.First() : null;
        return names;
    }

    /// <summary>The in-game name for a carried item, or the prettified stats name when none is known.</summary>
    public string Resolve(string? template, string? stats)
    {
        stats ??= "";
        if (!string.IsNullOrWhiteSpace(template))
        {
            if (_byTemplate.TryGetValue(template.Trim(), out var byTemplate) && !string.IsNullOrWhiteSpace(byTemplate))
                return byTemplate;
            // The template is known but not in any name list (for example a mod item):
            // do not guess from the stats name, which other items may share.
            return ItemCatalog.Friendly(stats);
        }
        // No template recorded: use the stats name only when every item with that stats
        // name has the same in-game name.
        if (stats.Length > 0 && _byStats.TryGetValue(stats, out var byStats) && !string.IsNullOrWhiteSpace(byStats))
            return byStats!;
        return ItemCatalog.Friendly(stats);
    }

    /// <summary>True when the template has an in-game name in the lists.</summary>
    public bool KnowsTemplate(string? template) =>
        !string.IsNullOrWhiteSpace(template) && _byTemplate.ContainsKey(template.Trim());
}
