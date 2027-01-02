namespace Bg3Editor.Core;

/// <summary>
/// game.character_creation.v0.BackgroundComponent: one row per character, the 16-byte background id.
/// Changing it is a same-size overwrite, so no other data in the save moves.
/// </summary>
public static class BackgroundStore
{
    public const string Table = "game.character_creation.v0.BackgroundComponent";
    public const string OriginTable = "game.character_creation.v0.OriginComponent";

    public static bool TablePresent(NewAgeBlob blob) =>
        blob.ByName.TryGetValue(Table, out var table) && table.RowLength == 16 && table.Owners != null;

    public static string? Read(NewAgeBlob blob, int entity)
    {
        if (!TablePresent(blob) || !blob.TryOwnerRow(Table, entity, out int row)) return null;
        return new LarianGuid(blob.Row(Table, row).ToArray()).ToText().ToLowerInvariant();
    }

    public static string? ReadOrigin(NewAgeBlob blob, int entity)
    {
        if (!blob.ByName.TryGetValue(OriginTable, out var table) || table.RowLength != 16 || table.Owners == null) return null;
        if (!blob.TryOwnerRow(OriginTable, entity, out int row)) return null;
        return new LarianGuid(blob.Row(OriginTable, row).ToArray()).ToText().ToLowerInvariant();
    }

    public static void Write(NewAgeBlob blob, int entity, string backgroundId, string characterName)
    {
        if (!TablePresent(blob) || !blob.TryOwnerRow(Table, entity, out int row))
            throw new SaveFormatException($"{characterName} has no background record in this save, so the background cannot be changed.");
        LarianGuid.Parse(backgroundId).Bytes.CopyTo(blob.Row(Table, row));
        blob.MarkChanged();
        if (!string.Equals(Read(blob, entity), backgroundId, StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{characterName}'s new background was not stored, so the save was not kept.");
    }
}
