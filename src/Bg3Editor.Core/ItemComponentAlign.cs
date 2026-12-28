using System.Text;
using System.Text.Json;

namespace Bg3Editor.Core;

/// <summary>
/// Matches CanShootThrough, Health, Use, and Participant presence to the
/// components a game-made spawn of that template actually carries.
/// </summary>
internal static class ItemComponentAlign
{
    private const string Shoot = "game.through.v0.CanShootThroughComponent";
    private const string Health = "game.stats.v0.HealthComponent";
    private const string Use = "game.stats.v0.UseComponent";
    private const string Combat = "game.combat.v0.ParticipantComponent";
    private const string Turn = "game.turn_based.v1.ParticipantComponent";

    private static readonly Lazy<Dictionary<string, Rule>> Rules = new(Load);

    public static bool Matches(NewAgeBlob blob, int entity, string template)
    {
        if (string.IsNullOrWhiteSpace(template) || !Rules.Value.TryGetValue(template, out var rule))
            return false;
        return FlagMatches(blob, entity, Shoot, rule.Shoot)
            && Present(blob, entity, Health) == rule.Health
            && BytesMatch(blob, entity, Use, rule.Use)
            && Present(blob, entity, Combat) == rule.Combat
            && Present(blob, entity, Turn) == rule.Turn;
    }

    public static void Apply(NewAgeBlob blob, int entity, CatalogItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Template) || !Rules.Value.TryGetValue(item.Template, out var rule))
            return;

        AlignFlag(blob, entity, Shoot, rule.Shoot, item.DisplayName);
        AlignPresence(blob, entity, Health, rule.Health, item.DisplayName);
        AlignBytes(blob, entity, Use, rule.Use, item.DisplayName);
        AlignPresence(blob, entity, Combat, rule.Combat, item.DisplayName);
        AlignPresence(blob, entity, Turn, rule.Turn, item.DisplayName);
    }

    private static bool Present(NewAgeBlob blob, int entity, string table) =>
        blob.TryOwnerRow(table, entity, out _);

    private static bool FlagMatches(NewAgeBlob blob, int entity, string table, string? hex)
    {
        bool present = blob.TryOwnerRow(table, entity, out int row);
        if (string.IsNullOrWhiteSpace(hex)) return !present;
        if (!present) return false;
        return Convert.ToHexString(blob.Row(table, row)).Equals(hex, StringComparison.OrdinalIgnoreCase);
    }

    private static bool BytesMatch(NewAgeBlob blob, int entity, string table, string? hex)
    {
        bool present = blob.TryOwnerRow(table, entity, out int row);
        if (string.IsNullOrWhiteSpace(hex)) return !present;
        if (!present) return false;
        return Convert.ToHexString(blob.Row(table, row)).Equals(hex, StringComparison.OrdinalIgnoreCase);
    }

    private static void AlignFlag(NewAgeBlob blob, int entity, string table, string? hex, string displayName)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            blob.DropOwnedRow(table, entity);
            return;
        }

        var bytes = Convert.FromHexString(hex);
        EnsureRow(blob, entity, table, bytes.Length, displayName);
        int row = blob.OwnerRow(table, entity);
        var current = blob.Row(table, row).ToArray();
        if (current.Length != bytes.Length)
            throw new SaveFormatException($"{displayName} has a {table} record of the wrong size.");
        bytes.CopyTo(current, 0);
        WriteOwnedRow(blob, table, row, current);
    }

    private static void AlignBytes(NewAgeBlob blob, int entity, string table, string? hex, string displayName)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            blob.DropOwnedRow(table, entity);
            return;
        }

        var bytes = Convert.FromHexString(hex);
        EnsureRow(blob, entity, table, bytes.Length, displayName);
        int row = blob.OwnerRow(table, entity);
        if (blob.Row(table, row).Length != bytes.Length)
            throw new SaveFormatException($"{displayName} has a {table} record of the wrong size.");
        WriteOwnedRow(blob, table, row, bytes);
    }

    private static void AlignPresence(NewAgeBlob blob, int entity, string table, bool wanted, string displayName)
    {
        bool present = blob.TryOwnerRow(table, entity, out _);
        if (wanted == present) return;
        if (!wanted)
        {
            blob.DropOwnedRow(table, entity);
            return;
        }

        int length = SampleLength(blob, table);
        if (length <= 0)
            throw new SaveFormatException($"{displayName} needs {table}, and this save has no record to copy.");
        EnsureRow(blob, entity, table, length, displayName);
    }

    private static void EnsureRow(NewAgeBlob blob, int entity, string table, int length, string displayName)
    {
        if (blob.TryOwnerRow(table, entity, out _)) return;
        if (!blob.ByName.ContainsKey(table))
            blob.EnsureOwnedTable(table, length);
        var sample = SampleRow(blob, table, length)
            ?? throw new SaveFormatException($"{displayName} needs {table}, and this save has no record to copy.");
        blob.AddRow(table, entity, sample);
    }

    private static int SampleLength(NewAgeBlob blob, string table)
    {
        if (blob.ByName.TryGetValue(table, out var existing) && existing.RowLength > 0)
            return existing.RowLength;
        return 0;
    }

    private static byte[]? SampleRow(NewAgeBlob blob, string table, int length)
    {
        if (!blob.ByName.TryGetValue(table, out var existing) || existing.RowCount == 0 || existing.RowLength != length)
            return null;
        return blob.Row(table, 0).ToArray();
    }

    private static void WriteOwnedRow(NewAgeBlob blob, string table, int row, byte[] bytes)
    {
        var record = blob.Require(table);
        blob.WriteData((ulong)(record.Start - NewAgeBlob.HeaderLength + row * record.RowLength), bytes);
    }

    private static Dictionary<string, Rule> Load()
    {
        var assembly = typeof(ItemComponentAlign).Assembly;
        string? name = assembly.GetManifestResourceNames().FirstOrDefault(resource => resource.EndsWith("ItemComponentRules.json", StringComparison.Ordinal));
        if (name == null)
            throw new SaveFormatException("The built-in item component map could not be read.");
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new SaveFormatException("The built-in item component map could not be read.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var map = JsonSerializer.Deserialize<Dictionary<string, Rule>>(reader.ReadToEnd(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new SaveFormatException("The built-in item component map is empty.");
        return new Dictionary<string, Rule>(map, StringComparer.OrdinalIgnoreCase);
    }

    private sealed class Rule
    {
        public string? Shoot { get; set; }
        public bool Health { get; set; }
        public string? Use { get; set; }
        public bool Combat { get; set; }
        public bool Turn { get; set; }
    }
}
