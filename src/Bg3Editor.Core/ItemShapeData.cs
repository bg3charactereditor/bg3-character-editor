using System.Text;
using System.Text.Json;

namespace Bg3Editor.Core;

/// <summary>
/// Template maps captured from game-made spawns. The built-in library itself
/// stores no template or key text. These maps name the verified kind, key
/// text, explosion projectile, factory variables, and row bytes for those
/// templates.
/// </summary>
internal static class ItemShapeData
{
    public const string PelvisTemplate = "9c3fcbb2-d080-49bd-b88a-4bf48a4080a8";
    public const string TollCollectorTemplate = "def9e410-c2a3-4132-a38c-f7dc436679ad";
    public const string SussurFlowerTemplate = "8706eab3-e05b-478d-833e-308379972dad";

    /// <summary>
    /// v1.0.3: the game points a Sussur Flower's sense row at the save's shared
    /// awareness row that holds 0, the same row its other items with that value
    /// use. It is not a record of its own. v1.0.2 appended a 64-byte copy that
    /// packing dropped, which left the pointer dangling.
    /// </summary>
    public const ulong SussurAwareness = 0;

    public static readonly byte[] SussurHistory = Convert.FromHexString(
        "80FBE8A2BDCEC1D2F4FB5AB2623E943C");

    public static readonly byte[] ExplosionTail = Convert.FromHexString(
        "000000000000000001000000000000000800000000000000000000000000000000000000000000000000000000000000");

    private static readonly Lazy<Dictionary<string, string>> Kinds = new(LoadKinds);
    private static readonly Lazy<Dictionary<string, KeyIdentity>> Keys = new(LoadKeys);
    private static readonly Lazy<Dictionary<string, string>> Blasts = new(LoadBlasts);
    private static readonly Lazy<Dictionary<string, List<FactoryVariable>>> Variables = new(LoadVariables);
    private static readonly Lazy<Dictionary<string, Dictionary<string, string>>> Rows = new(LoadRows);
    private static readonly Lazy<Dictionary<string, ulong>> Hashes = new(LoadHashes);
    private static readonly Lazy<HashSet<string>> Containers = new(LoadContainers);
    private static readonly HashSet<string> PlainContainerItems = new(StringComparer.OrdinalIgnoreCase)
    {
        "73786a58-63c7-407a-af07-b612cd2b11ec",
        "662c82b0-b1f8-42cc-9523-e7c02cf275b9",
        "254096e8-fb58-46e4-9d85-29a8f92f78e6"
    };

    public static bool IsRefused(string template) =>
        template.Equals(PelvisTemplate, StringComparison.OrdinalIgnoreCase)
        || template.Equals(TollCollectorTemplate, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A carried container that owns a private inventory. The three templates
    /// that look like containers but have no inventory are not in this set.
    /// </summary>
    public static bool IsCarriedContainer(string template) =>
        !string.IsNullOrWhiteSpace(template) && Containers.Value.Contains(template);

    public static bool IsPlainContainerItem(string template) =>
        !string.IsNullOrWhiteSpace(template) && PlainContainerItems.Contains(template);

    public static bool IsRefusedContainer(string template, string displayName) =>
        IsCarriedContainer(template);

    public static bool TryKind(string template, out string kind) =>
        Kinds.Value.TryGetValue(template, out kind!);

    public static bool TryKey(string template, out KeyIdentity key) =>
        Keys.Value.TryGetValue(template, out key!);

    public static bool TryBlast(string template, out string projectile) =>
        Blasts.Value.TryGetValue(template, out projectile!);

    public static bool TryVariables(string template, out List<FactoryVariable> variables) =>
        Variables.Value.TryGetValue(template, out variables!);

    public static bool TryRows(string template, out Dictionary<string, string> rows) =>
        Rows.Value.TryGetValue(template, out rows!);

    public static bool TryTableHash(string table, out ulong hash) =>
        Hashes.Value.TryGetValue(table, out hash);

    private static Dictionary<string, string> LoadKinds()
    {
        var map = Read<Dictionary<string, string>>("ItemKindMap.json");
        return new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, KeyIdentity> LoadKeys()
    {
        var map = Read<Dictionary<string, KeyIdentity>>("ItemKeyMap.json");
        return new Dictionary<string, KeyIdentity>(map, StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> LoadBlasts()
    {
        var map = Read<Dictionary<string, string>>("ItemBlastMap.json");
        return new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, List<FactoryVariable>> LoadVariables()
    {
        var map = Read<Dictionary<string, List<FactoryVariable>>>("ItemVariableMap.json");
        return new Dictionary<string, List<FactoryVariable>>(map, StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, Dictionary<string, string>> LoadRows()
    {
        var map = Read<Dictionary<string, Dictionary<string, string>>>("ItemRowDefaults.json");
        return new Dictionary<string, Dictionary<string, string>>(map, StringComparer.OrdinalIgnoreCase);
    }

    private static HashSet<string> LoadContainers()
    {
        var list = Read<List<string>>("ItemContainerRefuse.json");
        return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, ulong> LoadHashes()
    {
        var map = Read<Dictionary<string, string>>("ItemTableHash.json");
        var hashes = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (var pair in map)
            hashes[pair.Key] = Convert.ToUInt64(pair.Value, 16);
        return hashes;
    }

    private static T Read<T>(string file)
    {
        var assembly = typeof(ItemShapeData).Assembly;
        string? name = assembly.GetManifestResourceNames().FirstOrDefault(resource => resource.EndsWith(file, StringComparison.Ordinal));
        if (name == null)
            throw new SaveFormatException($"The built-in {file} map could not be read.");
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new SaveFormatException($"The built-in {file} map could not be read.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return JsonSerializer.Deserialize<T>(reader.ReadToEnd(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new SaveFormatException($"The built-in {file} map is empty.");
    }
}

internal sealed class KeyIdentity
{
    public string Name { get; set; } = "";
    public int Id { get; set; }
}

internal sealed class FactoryVariable
{
    public string Key { get; set; } = "";
    public int KeyType { get; set; }
    public int Type { get; set; }
    public string Value { get; set; } = "";
}
