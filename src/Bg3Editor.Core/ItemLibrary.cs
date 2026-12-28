using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bg3Editor.Core;

/// <summary>
/// Structural records captured from game-made items. A record stores the
/// components, flag bytes, row sizes, and factory shape the self-check
/// compares. It does not store a template, stats name, display name, or icon.
/// </summary>
public static class ItemLibrary
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "game.inventory.v0.WieldingComponent",
        "game.inventory.v0.WieldedComponent",
        "game.item.v0.IsStoryItemComponent",
        "game.inventory.v0.MemberComponent",
        "game.inventory.v0.NewStackComponent",
        "game.inventory.v0.StackMemberComponent"
    };

    internal static readonly string[] FlagTables =
    {
        "game.item.v0.ItemComponent",
        "game.item.v0.CanMoveComponent",
        "game.through.v0.CanSeeThroughComponent",
        "game.through.v0.CanShootThroughComponent",
        "game.v0.IsGlobalComponent",
        "game.v0.LevelIsOwnerComponent",
        "game.v0.SavegameComponent",
        "game.v0.OwnedAsLootComponent",
        "game.through.v0.CanWalkThroughComponent",
        "game.item.v0.HasOpenedComponent",
        "game.inventory.v0.CanBeInComponent",
        "game.inventory.v1.EntityHasGeneratedTreasureComponent"
    };

    private static ItemLibraryDocument? _builtIn;
    private static readonly AsyncLocal<ItemLibraryDocument?> OverrideValue = new();
    private static readonly AsyncLocal<bool> ForceLibraryValue = new();
    private static readonly AsyncLocal<bool> LibraryOnlyValue = new();

    internal static ItemLibraryDocument? Override
    {
        get => OverrideValue.Value;
        set => OverrideValue.Value = value;
    }

    /// <summary>
    /// When set, an add skips donors already in the save and uses the library
    /// record for that kind. Used to check the library path on a save that
    /// already has a real item of the same kind.
    /// </summary>
    internal static bool ForceLibrary
    {
        get => ForceLibraryValue.Value;
        set => ForceLibraryValue.Value = value;
    }

    /// <summary>
    /// When set, an add uses the library record even if the save already has a
    /// real item of that kind. Used to check that every captured kind can be
    /// written without a same-kind donor.
    /// </summary>
    internal static bool LibraryOnly
    {
        get => LibraryOnlyValue.Value;
        set => LibraryOnlyValue.Value = value;
    }

    public static ItemLibraryDocument BuiltIn => _builtIn ??= LoadBuiltIn();

    public static ItemLibraryDocument Active => Override ?? BuiltIn;

    public static ItemLibraryRecord? Find(string kind) =>
        Active.Records.FirstOrDefault(record => record.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase));

    public static ItemLibraryDocument Capture(string beforePath, string afterPath)
    {
        var before = ReadSave(beforePath);
        var after = ReadSave(afterPath);
        var beforeIds = before.Items.Select(item => item.EntityId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var chosen = new Dictionary<string, (ItemLibraryRecord Record, int Score)>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in after.Items)
        {
            if (beforeIds.Contains(item.EntityId)) continue;
            if (!after.Blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (after.Blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            if (!after.Blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out _)) continue;
            if (!after.Blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out _)) continue;

            string icon = ReadIcon(after.Blob, entity);
            string kind = after.Blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _)
                ? "container"
                : ItemKind.Of(item.Stats, "", "", icon);
            var record = ReadRecord(after.Globals, after.Blob, item.EntityId, entity, kind);
            int score = 0;
            if (after.Blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _)) score += 4;
            if (!after.Blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _)) score += 8;
            if (record.VariableCount > 0) score += 3;
            if (!chosen.TryGetValue(kind, out var current)
                || score < current.Score
                || (score == current.Score && record.Stacked && !current.Record.Stacked))
                chosen[kind] = (record, score);
        }

        return new ItemLibraryDocument
        {
            Version = 1,
            Records = chosen.Values.Select(value => value.Record).OrderBy(record => record.Kind, StringComparer.Ordinal).ToList()
        };
    }

    /// <summary>
    /// Fills kinds that a capture pair did not spawn, using a matching
    /// game-made item already in the after save. A battleaxe that was already
    /// in the before save is recorded this way.
    /// </summary>
    public static void FillMissingTemplates(ItemLibraryDocument document, string savePath, IReadOnlyCollection<string> templates)
    {
        var have = document.Records.Select(record => record.Kind).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = new HashSet<string>(templates, StringComparer.OrdinalIgnoreCase);
        var save = ReadSave(savePath);
        var chosen = new Dictionary<string, (ItemLibraryRecord Record, int Score)>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in save.Items)
        {
            if (!wanted.Contains(item.Template)) continue;
            if (!save.Blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (save.Blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            if (!save.Blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out _)) continue;
            if (!save.Blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out _)) continue;
            string icon = ReadIcon(save.Blob, entity);
            string kind = save.Blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _)
                ? "container"
                : ItemKind.Of(item.Stats, "", "", icon);
            if (have.Contains(kind)) continue;
            var record = ReadRecord(save.Globals, save.Blob, item.EntityId, entity, kind);
            int score = 0;
            if (save.Blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _)) score += 4;
            if (!save.Blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _)) score += 8;
            if (record.VariableCount > 0) score += 3;
            if (!chosen.TryGetValue(kind, out var current)
                || score < current.Score
                || (score == current.Score && record.Stacked && !current.Record.Stacked))
                chosen[kind] = (record, score);
        }
        foreach (var pair in chosen)
            document.Records.Add(pair.Value.Record);
        document.Records = document.Records.OrderBy(record => record.Kind, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Records one game-made item already in a save. Used when a capture pair
    /// did not create a new entity for that kind.
    /// </summary>
    public static ItemLibraryRecord? CaptureStats(string savePath, string stats)
    {
        var save = ReadSave(savePath);
        ItemLibraryRecord? best = null;
        int bestScore = int.MaxValue;
        foreach (var item in save.Items)
        {
            if (!item.Stats.Equals(stats, StringComparison.OrdinalIgnoreCase)) continue;
            if (!save.Blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (save.Blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            if (!save.Blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out _)) continue;
            if (!save.Blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out _)) continue;
            string icon = ReadIcon(save.Blob, entity);
            string kind = save.Blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _)
                ? "container"
                : ItemKind.Of(item.Stats, "", "", icon);
            var record = ReadRecord(save.Globals, save.Blob, item.EntityId, entity, kind);
            int score = 0;
            if (save.Blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _)) score += 4;
            if (!save.Blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _)) score += 8;
            if (record.VariableCount > 0) score += 3;
            if (score < bestScore)
            {
                bestScore = score;
                best = record;
            }
        }
        return best;
    }

    /// <summary>
    /// Keeps every kind from the preferred capture, then fills any kind that
    /// capture did not record from the earlier library.
    /// </summary>
    public static ItemLibraryDocument Merge(ItemLibraryDocument preferred, ItemLibraryDocument fallback)
    {
        var records = new Dictionary<string, ItemLibraryRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in fallback.Records)
            records[record.Kind] = record;
        foreach (var record in preferred.Records)
            records[record.Kind] = record;
        return new ItemLibraryDocument
        {
            Version = 1,
            Records = records.Values.OrderBy(record => record.Kind, StringComparer.Ordinal).ToList()
        };
    }

    public static string ToJson(ItemLibraryDocument document) =>
        JsonSerializer.Serialize(document, JsonOptions);

    public static ItemLibraryDocument FromJson(string json) =>
        JsonSerializer.Deserialize<ItemLibraryDocument>(json, JsonOptions)
        ?? throw new SaveFormatException("The item library file is empty.");

    public static void Write(string path, ItemLibraryDocument document) =>
        File.WriteAllText(path, ToJson(document));

    public static void RequireNoIdentity(ItemLibraryDocument document)
    {
        string json = ToJson(document);
        if (System.Text.RegularExpressions.Regex.IsMatch(json, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"))
            throw new SaveFormatException("The item library stores a template identifier.");
        foreach (var record in document.Records)
        {
            if (LooksLikeGuid(record.Kind) || record.Kind.Contains("WPN_", StringComparison.OrdinalIgnoreCase) || record.Kind.Contains("OBJ_", StringComparison.OrdinalIgnoreCase) || record.Kind.Contains("Item_", StringComparison.OrdinalIgnoreCase))
                throw new SaveFormatException("The item library stores an item identity.");
        }
    }

    private static ItemLibraryDocument LoadBuiltIn()
    {
        var assembly = typeof(ItemLibrary).Assembly;
        string? name = assembly.GetManifestResourceNames().FirstOrDefault(resource => resource.EndsWith("ItemLibrary.json", StringComparison.Ordinal));
        if (name == null)
            return new ItemLibraryDocument { Version = 1, Records = new List<ItemLibraryRecord>() };
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new SaveFormatException("The built-in item library could not be read.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var document = FromJson(reader.ReadToEnd());
        RequireNoIdentity(document);
        return document;
    }

    private static ItemLibraryRecord ReadRecord(LsfDocument globals, NewAgeBlob blob, string entityId, int entity, string kind)
    {
        var components = new List<string>();
        var flags = new Dictionary<string, string>(StringComparer.Ordinal);
        var rowLengths = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var table in blob.Tables)
        {
            if (table.Owners == null || !table.Owners.Contains(entity)) continue;
            if (Ignored.Contains(table.Name)) continue;
            components.Add(table.Name);
            rowLengths[table.Name] = table.RowLength;
            if (FlagTables.Contains(table.Name) && blob.TryOwnerRow(table.Name, entity, out int row))
                flags[table.Name] = Convert.ToHexString(blob.Row(table.Name, row));
        }
        components.Sort(StringComparer.Ordinal);

        var factory = FindFactory(globals, entityId);
        var children = factory == null
            ? new List<string>()
            : factory.Value.Item.Children.Select(child => child.Name).ToList();
        int variables = factory == null ? 0 : VariableCount(factory.Value.Item);
        bool stacked = blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _);

        return new ItemLibraryRecord
        {
            Kind = kind,
            Stacked = stacked,
            Components = components,
            Flags = flags,
            RowLengths = rowLengths,
            FactoryChildren = children,
            VariableCount = variables
        };
    }

    private static (LspkPackage Package, LsfDocument Globals, NewAgeBlob Blob, List<ItemAdder.FactoryItem> Items) ReadSave(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        return (package, globals, blob, ItemAdder.ReadFactoryItems(globals));
    }

    private static (LsfNode Creator, LsfNode Item)? FindFactory(LsfDocument globals, string entityId)
    {
        var factory = globals.Nodes.FirstOrDefault(n => n.Name == "ItemFactory");
        var creators = factory?.Children.FirstOrDefault(c => c.Name == "Creators");
        var items = factory?.Children.FirstOrDefault(c => c.Name == "Items");
        if (creators == null || items == null) return null;
        var creatorList = creators.Children.Where(c => c.Name == "Creator").ToList();
        var itemList = items.Children.Where(c => c.Name == "Item").ToList();
        int count = Math.Min(creatorList.Count, itemList.Count);
        for (int i = 0; i < count; i++)
        {
            var entity = globals.FindAttribute(creatorList[i], "Entity");
            if (entity is { Value.Length: 16 } && new LarianGuid(entity.Value).ToText().Equals(entityId, StringComparison.OrdinalIgnoreCase))
                return (creatorList[i], itemList[i]);
        }
        return null;
    }

    private static int VariableCount(LsfNode item)
    {
        var manager = item.Children.FirstOrDefault(c => c.Name == "VariableManager");
        if (manager == null) return 0;
        return CountNamed(manager, "VariablesVariant");
    }

    private static int CountNamed(LsfNode node, string name)
    {
        int count = node.Name == name ? 1 : 0;
        foreach (var child in node.Children)
            count += CountNamed(child, name);
        return count;
    }

    internal static string ReadIcon(NewAgeBlob blob, int entity)
    {
        if (!blob.TryOwnerRow("game.icons.v2.Component", entity, out int row)) return "";
        var data = blob.Row("game.icons.v2.Component", row);
        if (data.Length < 16) return "";
        ulong begin = BinaryUtil.U64(data, 0);
        ulong end = BinaryUtil.U64(data, 8);
        if (end < begin + 12 || end - begin > 200) return "";
        var record = blob.ReadData(begin, (int)(end - begin));
        uint length = BinaryUtil.U32(record, 8);
        if (length == 0 || length > 120) return "";
        try { return BinaryUtil.ReadCString(blob.ReadData(BinaryUtil.U64(record, 0), (int)length)); }
        catch { return ""; }
    }

    private static bool LooksLikeGuid(string text) => Guid.TryParse(text, out _);
}

public sealed class ItemLibraryDocument
{
    public int Version { get; set; } = 1;
    public List<ItemLibraryRecord> Records { get; set; } = new();
}

public sealed class ItemLibraryRecord
{
    public string Kind { get; set; } = "";
    public bool Stacked { get; set; }
    public List<string> Components { get; set; } = new();
    public Dictionary<string, string> Flags { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> RowLengths { get; set; } = new(StringComparer.Ordinal);
    public List<string> FactoryChildren { get; set; } = new();
    public int VariableCount { get; set; }
}
