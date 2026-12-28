namespace Bg3Editor.Core;

public sealed class CatalogItem
{
    public required string Stats { get; init; }
    public required string Template { get; init; }
    public required string DisplayName { get; init; }
    public required bool Stackable { get; init; }
    public required bool FromGame { get; init; }
    public string Rarity { get; init; } = "";
    public string Slot { get; init; } = "";
    public string StatsType { get; init; } = "";
    public string Icon { get; init; } = "";
    public string ProficiencyGroup { get; init; } = "";
    public string ItemUseType { get; init; } = "";
    public string ObjectCategory { get; init; } = "";
    public string ItemGroup { get; init; } = "";
    public string Shield { get; init; } = "";
    public string ArmorType { get; init; } = "";
    public bool InventoryType { get; init; }
    public bool ContainerAutoAddOnPickup { get; init; }

    public CatalogItem WithStats(string stats, bool? stackable = null) => new()
    {
        Stats = stats,
        Template = Template,
        DisplayName = DisplayName,
        Stackable = stackable ?? Stackable,
        FromGame = FromGame,
        Rarity = Rarity,
        Slot = Slot,
        StatsType = StatsType,
        Icon = Icon,
        ProficiencyGroup = ProficiencyGroup,
        ItemUseType = ItemUseType,
        ObjectCategory = ObjectCategory,
        ItemGroup = ItemGroup,
        Shield = Shield,
        ArmorType = ArmorType,
        InventoryType = InventoryType,
        ContainerAutoAddOnPickup = ContainerAutoAddOnPickup
    };
}

/// <summary>
/// Item names come from the built-in base-game library, from the open save, and
/// from the player's own game files when those files are present. The editor
/// does not copy or store the game's package files.
/// </summary>
public sealed class ItemCatalog
{
    public List<CatalogItem> Items { get; } = new();
    public string SourceNote { get; private set; } = "";
    private Dictionary<string, CatalogItem>? _byTemplate;
    private Dictionary<string, CatalogItem>? _byStats;

    public static string DefaultGameFolder() =>
        GameInstall.Find() ?? "";

    public static ItemCatalog FromSave(LsfDocument globals, NewAgeBlob blob, string? gameFolder) =>
        FromSave(globals, blob, gameFolder, readGameFiles: true);

    public static ItemCatalog FromSave(LsfDocument globals, NewAgeBlob blob, string? gameFolder, bool readGameFiles)
    {
        using var catalogTrace = SaveTrace.Measure("item catalog");
        var catalog = new ItemCatalog();
        var stacked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in ItemAdder.ReadFactoryItems(globals))
        {
            if (string.IsNullOrWhiteSpace(item.Stats)) continue;
            if (blob.EntityIndex.TryGetValue(item.EntityId, out int entity)
                && blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _))
                stacked.Add(item.Stats);
        }

        var byTemplate = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
        var owningTemplates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in ItemAdder.ReadFactoryItems(globals))
        {
            if (string.IsNullOrWhiteSpace(item.Template)) continue;
            if (blob.EntityIndex.TryGetValue(item.EntityId, out int entity)
                && blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _))
                owningTemplates.Add(item.Template);
        }
        var saveStatsByTemplate = SaveStatsByTemplate(globals, blob);
        string? gameNote = null;
        string? resolvedGame = readGameFiles ? GameInstall.Find(gameFolder) : null;
        if (!readGameFiles)
        {
            gameNote = "Search for an item to load the list from the game files.";
        }
        else if (resolvedGame != null)
        {
            try
            {
                foreach (var gameItem in GameItemCatalog.Read(resolvedGame))
                {
                    if (gameItem.StoryItem) continue;
                    // A root template can inherit OBJ_GenericLootItem while the
                    // save already stores the stats name the game wrote for that
                    // template, such as OBJ_Bag_AlchemyPouch.
                    string stats = saveStatsByTemplate.TryGetValue(gameItem.Template, out string? written) && !string.IsNullOrWhiteSpace(written)
                        ? written
                        : gameItem.Stats;
                    if (ItemCatalogFilter.IsExcluded(gameItem.Template, stats, gameItem.DisplayName, gameItem.Slot)) continue;
                    byTemplate[gameItem.Template] = new CatalogItem
                    {
                        Stats = stats,
                        Template = gameItem.Template,
                        DisplayName = gameItem.DisplayName,
                        Stackable = gameItem.Stackable,
                        FromGame = true,
                        Rarity = gameItem.Rarity,
                        Slot = gameItem.Slot,
                        StatsType = gameItem.StatsType,
                        Icon = gameItem.Icon,
                        ProficiencyGroup = gameItem.ProficiencyGroup,
                        ItemUseType = gameItem.ItemUseType,
                        ObjectCategory = gameItem.ObjectCategory,
                        ItemGroup = gameItem.ItemGroup,
                        Shield = gameItem.Shield,
                        ArmorType = gameItem.ArmorType,
                        InventoryType = gameItem.InventoryType || owningTemplates.Contains(gameItem.Template),
                        ContainerAutoAddOnPickup = gameItem.ContainerAutoAddOnPickup
                    };
                }
                // Live files skip story-flagged quest items. Merge the verified
                // built-in records that are not already listed, without replacing
                // a live template or bringing back a refused item.
                AddBuiltInItems(byTemplate, saveStatsByTemplate, owningTemplates);
                gameNote = "Items come from the game files in " + resolvedGame + ".";
            }
            catch (Exception ex)
            {
                AddBuiltInItems(byTemplate, saveStatsByTemplate, owningTemplates);
                gameNote = "The game files could not be read, so the list uses the built-in base-game item library and items already in this save. " + ex.Message;
            }
        }
        else
        {
            AddBuiltInItems(byTemplate, saveStatsByTemplate, owningTemplates);
            gameNote = "Baldur's Gate 3 was not found, so the list uses the built-in base-game item library and items already in this save. Choose the game folder to load the full live catalog.";
        }

        foreach (var group in ItemAdder.ReadFactoryItems(globals)
            .Where(i => !string.IsNullOrWhiteSpace(i.Stats))
            .GroupBy(i => i.Template + "|" + i.Stats, StringComparer.OrdinalIgnoreCase))
        {
            var first = group.First();
            if (!string.IsNullOrWhiteSpace(first.Template) && byTemplate.ContainsKey(first.Template))
                continue;
            bool ownsInventory = group.Any(item =>
                blob.EntityIndex.TryGetValue(item.EntityId, out int entity)
                && blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _));
            var saveItem = new CatalogItem
            {
                Stats = first.Stats,
                Template = first.Template,
                DisplayName = Friendly(first.Stats),
                Stackable = stacked.Contains(first.Stats) || first.Stats.Contains("Gold", StringComparison.OrdinalIgnoreCase),
                FromGame = false,
                Rarity = "",
                InventoryType = ownsInventory
            };
            if (ItemCatalogFilter.IsExcluded(saveItem)) continue;
            byTemplate[string.IsNullOrWhiteSpace(first.Template) ? first.Stats : first.Template] = saveItem;
        }

        catalog.Items.AddRange(byTemplate.Values);
        catalog.Items.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        catalog.SourceNote = gameNote ?? "";
        catalog.Index();
        return catalog;
    }

    private static void AddBuiltInItems(
        Dictionary<string, CatalogItem> byTemplate,
        Dictionary<string, string> saveStatsByTemplate,
        HashSet<string> owningTemplates)
    {
        foreach (var builtIn in BuiltInItemCatalog.All)
        {
            if (byTemplate.ContainsKey(builtIn.Template))
                continue;
            string stats = saveStatsByTemplate.TryGetValue(builtIn.Template, out string? written) && !string.IsNullOrWhiteSpace(written)
                ? written
                : builtIn.Stats;
            byTemplate[builtIn.Template] = builtIn.WithStats(stats, builtIn.Stackable);
            if (owningTemplates.Contains(builtIn.Template))
            {
                var current = byTemplate[builtIn.Template];
                byTemplate[builtIn.Template] = new CatalogItem
                {
                    Stats = current.Stats,
                    Template = current.Template,
                    DisplayName = current.DisplayName,
                    Stackable = current.Stackable,
                    FromGame = true,
                    Rarity = current.Rarity,
                    Slot = current.Slot,
                    StatsType = current.StatsType,
                    Icon = current.Icon,
                    ProficiencyGroup = current.ProficiencyGroup,
                    ItemUseType = current.ItemUseType,
                    ObjectCategory = current.ObjectCategory,
                    ItemGroup = current.ItemGroup,
                    Shield = current.Shield,
                    ArmorType = current.ArmorType,
                    InventoryType = true,
                    ContainerAutoAddOnPickup = current.ContainerAutoAddOnPickup
                };
            }
        }
    }

    public CatalogItem? Find(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        Index();
        if (_byTemplate!.TryGetValue(key, out var byTemplate)) return byTemplate;
        return _byStats!.TryGetValue(key, out var byStats) ? byStats : null;
    }

    private void Index()
    {
        if (_byTemplate != null && _byStats != null) return;
        _byTemplate = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
        _byStats = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
        var statsNameCounts = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items)
        {
            if (string.IsNullOrWhiteSpace(item.Stats)) continue;
            if (!statsNameCounts.TryGetValue(item.Stats, out var counts))
            {
                counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                statsNameCounts[item.Stats] = counts;
            }
            counts[item.DisplayName] = counts.TryGetValue(item.DisplayName, out int n) ? n + 1 : 1;
        }
        foreach (var item in Items)
        {
            if (!string.IsNullOrWhiteSpace(item.Template))
                _byTemplate.TryAdd(item.Template, item);
            if (string.IsNullOrWhiteSpace(item.Stats)) continue;
            if (!_byStats.TryGetValue(item.Stats, out var existing))
            {
                _byStats[item.Stats] = item;
                continue;
            }
            bool candidatePreferred = BuiltInItemCatalog.PreferredTemplates.Contains(item.Template);
            bool existingPreferred = BuiltInItemCatalog.PreferredTemplates.Contains(existing.Template);
            if (candidatePreferred != existingPreferred)
            {
                if (candidatePreferred) _byStats[item.Stats] = item;
                continue;
            }
            var counts = statsNameCounts[item.Stats];
            int existingCount = counts.TryGetValue(existing.DisplayName, out int a) ? a : 0;
            int candidateCount = counts.TryGetValue(item.DisplayName, out int b) ? b : 0;
            if (candidateCount > existingCount
                || (candidateCount == existingCount && item.DisplayName.Length > existing.DisplayName.Length))
                _byStats[item.Stats] = item;
        }
    }

    /// <summary>
    /// Stats name already stored for a template in this save. A carried copy
    /// wins over a world copy when both exist.
    /// </summary>
    private static readonly object SaveStatsGate = new();
    private static LsfDocument? _saveStatsDocument;
    private static NewAgeBlob? _saveStatsBlob;
    private static Dictionary<string, string>? _saveStats;

    internal static Dictionary<string, string> SaveStatsByTemplate(LsfDocument globals, NewAgeBlob blob)
    {
        lock (SaveStatsGate)
        {
            if (_saveStats != null
                && ReferenceEquals(_saveStatsDocument, globals)
                && ReferenceEquals(_saveStatsBlob, blob))
                return _saveStats;
        }

        var carried = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var any = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in ItemAdder.ReadFactoryItems(globals))
        {
            if (string.IsNullOrWhiteSpace(item.Template) || string.IsNullOrWhiteSpace(item.Stats)) continue;
            any.TryAdd(item.Template, item.Stats);
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (!blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _)) continue;
            carried.TryAdd(item.Template, item.Stats);
        }
        foreach (var pair in any)
            carried.TryAdd(pair.Key, pair.Value);
        lock (SaveStatsGate)
        {
            _saveStatsDocument = globals;
            _saveStatsBlob = blob;
            _saveStats = carried;
        }
        return carried;
    }

    public IEnumerable<CatalogItem> Search(string query, int limit = 40)
    {
        if (string.IsNullOrWhiteSpace(query)) return Items.Take(limit);
        var words = query.Replace("+", " ", StringComparison.Ordinal)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(word => word.Length > 1 && word is not ("of" or "the" or "and"))
            .ToArray();
        if (words.Length == 0) return Items.Take(limit);
        return Items.Where(item => words.All(word =>
            item.DisplayName.Contains(word, StringComparison.OrdinalIgnoreCase)
            || item.Stats.Contains(word, StringComparison.OrdinalIgnoreCase)
            || item.Template.Contains(word, StringComparison.OrdinalIgnoreCase)
            || Friendly(item.Stats).Contains(word, StringComparison.OrdinalIgnoreCase))).Take(limit);
    }

    public static string Friendly(string stats)
    {
        var text = stats.Replace("OBJ_", "").Replace("WPN_", "").Replace("ARM_", "").Replace('_', ' ');
        return string.IsNullOrWhiteSpace(text) ? stats : text;
    }
}
