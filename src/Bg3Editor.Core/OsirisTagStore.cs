namespace Bg3Editor.Core;

/// <summary>
/// Patch 8 keeps tags given by story scripts (Osiris SetTag) in
/// game.tags.v0.OsirisComponent. Every character has a row: a begin and end
/// pointer to a packed list of 16-byte tag IDs. An empty list is stored as
/// all FF bytes. The game adds a new tag to the end of the list. Class, race
/// and other tags rebuilt on load are not in this list.
/// </summary>
public static class OsirisTagStore
{
    public const string Table = "game.tags.v0.OsirisComponent";
    private const int IdLength = 16;

    public static bool TablePresent(NewAgeBlob blob) =>
        blob.ByName.TryGetValue(Table, out var table) && table.RowLength == 16 && table.Owners != null;

    public static bool HasList(NewAgeBlob blob, int entity) =>
        TablePresent(blob) && blob.TryOwnerRow(Table, entity, out _);

    /// <summary>Tag IDs in stored order, or null when the list cannot be read safely.</summary>
    public static List<string>? TryRead(NewAgeBlob blob, int entity)
    {
        if (!TablePresent(blob) || !blob.TryOwnerRow(Table, entity, out int row)) return null;
        ulong begin = blob.ReadU64(Table, row, 0);
        ulong end = blob.ReadU64(Table, row, 8);
        var ids = new List<string>();
        if (begin == ulong.MaxValue && end == ulong.MaxValue) return ids;
        if (end < begin || (end - begin) % IdLength != 0 || end > blob.DataSize || end - begin > 4096 * IdLength) return null;
        for (ulong at = begin; at < end; at += IdLength)
            ids.Add(new LarianGuid(blob.ReadData(at, IdLength).ToArray()).ToText().ToLowerInvariant());
        return ids;
    }

    public static List<string> Read(NewAgeBlob blob, int entity) => TryRead(blob, entity) ?? new List<string>();

    public static void Add(NewAgeBlob blob, int entity, CharacterTag tag, string characterName)
    {
        var current = Require(blob, entity, characterName);
        if (current.Contains(tag.Id, StringComparer.OrdinalIgnoreCase))
            throw new SaveFormatException($"{characterName} already has the {tag.DisplayName} tag.");
        var ids = current.Append(tag.Id.ToLowerInvariant()).ToList();
        WriteList(blob, entity, ids);
        if (!Read(blob, entity).Contains(tag.Id, StringComparer.OrdinalIgnoreCase))
            throw new SaveFormatException($"The {tag.DisplayName} tag was not stored, so the save was not kept.");
    }

    public static void Remove(NewAgeBlob blob, int entity, CharacterTag tag, string characterName)
    {
        var current = Require(blob, entity, characterName);
        if (!current.Contains(tag.Id, StringComparer.OrdinalIgnoreCase))
            throw new SaveFormatException($"{characterName} does not have the {tag.DisplayName} tag.");
        var ids = current.Where(id => !id.Equals(tag.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        WriteList(blob, entity, ids);
        if (Read(blob, entity).Contains(tag.Id, StringComparer.OrdinalIgnoreCase))
            throw new SaveFormatException($"The {tag.DisplayName} tag was still stored, so the save was not kept.");
    }

    /// <summary>
    /// Background change: puts newId where oldId is in the character's stored list. The list keeps its
    /// length and place, so nothing else in the save moves. When the character already has newId, oldId
    /// is removed instead.
    /// </summary>
    public static void ReplaceInPlace(NewAgeBlob blob, int entity, string oldId, string newId, string characterName)
    {
        var current = Require(blob, entity, characterName);
        int index = current.FindIndex(id => id.Equals(oldId, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            throw new SaveFormatException($"{characterName} does not have that tag in the story tag list.");
        if (current.Contains(newId, StringComparer.OrdinalIgnoreCase))
        {
            WriteList(blob, entity, current.Where((_, i) => i != index).ToList());
        }
        else
        {
            int row = blob.OwnerRow(Table, entity);
            ulong begin = blob.ReadU64(Table, row, 0);
            blob.WriteData(begin + (ulong)(index * IdLength), LarianGuid.Parse(newId).Bytes);
        }
        var after = Read(blob, entity);
        if (after.Contains(oldId, StringComparer.OrdinalIgnoreCase) || !after.Contains(newId, StringComparer.OrdinalIgnoreCase))
            throw new SaveFormatException($"{characterName}'s background tag was not stored, so the save was not kept.");
    }

    private static List<string> Require(NewAgeBlob blob, int entity, string characterName)
    {
        if (!TablePresent(blob))
            throw new SaveFormatException("This save has no story tag list, so tags cannot be changed.");
        if (!blob.TryOwnerRow(Table, entity, out _))
            throw new SaveFormatException($"{characterName} has no story tag list in this save, so tags cannot be changed.");
        return TryRead(blob, entity)
            ?? throw new SaveFormatException($"{characterName}'s story tag list could not be read, so it was left unchanged.");
    }

    /// <summary>
    /// The game packs every character's tag array back to back, in table row
    /// order, in one region. The whole region is rewritten in that order at the
    /// same place, so the edited list stays where the game would put it; the old
    /// copy is no longer referenced and the packer drops it.
    /// </summary>
    private static void WriteList(NewAgeBlob blob, int entity, List<string> ids)
    {
        int editRow = blob.OwnerRow(Table, entity);
        var table = blob.Require(Table);
        var lists = new byte[]?[table.RowCount];
        ulong regionStart = ulong.MaxValue, previousEnd = 0;
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong begin = blob.ReadU64(Table, row, 0), end = blob.ReadU64(Table, row, 8);
            if (begin == ulong.MaxValue) continue;
            if (regionStart == ulong.MaxValue) regionStart = begin;
            else if (begin != previousEnd)
                throw new SaveFormatException("The story tag lists in this save are not laid out the way the game writes them, so tags were left unchanged.");
            previousEnd = end;
            lists[row] = blob.ReadData(begin, checked((int)(end - begin))).ToArray();
        }
        if (regionStart == ulong.MaxValue)
            throw new SaveFormatException("No character in this save has a story tag list to place a new tag beside, so tags were left unchanged.");
        if (ids.Count == 0)
            lists[editRow] = null;
        else
        {
            var bytes = new byte[ids.Count * IdLength];
            for (int i = 0; i < ids.Count; i++)
                LarianGuid.Parse(ids[i]).Bytes.CopyTo(bytes, i * IdLength);
            lists[editRow] = bytes;
        }
        var region = lists.Where(list => list != null).SelectMany(list => list!).ToArray();
        // The array just before the region (in game saves, the voice tag list)
        // ends exactly where the region starts. That end must stay put; the
        // insert would otherwise stretch that array over the new region.
        var rowSites = new HashSet<ulong>();
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong site = (ulong)(table.Start - NewAgeBlob.HeaderLength + row * table.RowLength);
            rowSites.Add(site);
            rowSites.Add(site + 8);
        }
        var endsAtRegion = new List<ulong>();
        for (ulong site = 0; site + 8 <= blob.DataSize; site += 8)
            if (!rowSites.Contains(site) && BinaryUtil.U64(blob.Bytes, NewAgeBlob.HeaderLength + (int)site) == regionStart)
                endsAtRegion.Add(site);
        blob.Insert(regionStart, region);
        foreach (ulong site in endsAtRegion)
        {
            ulong moved = site >= regionStart ? site + (ulong)region.Length : site;
            BinaryUtil.WriteU64(blob.Bytes, NewAgeBlob.HeaderLength + (int)moved, regionStart);
        }
        table = blob.Require(Table);
        ulong cursor = regionStart;
        for (int row = 0; row < table.RowCount; row++)
        {
            int at = table.Start + row * table.RowLength;
            if (lists[row] == null)
            {
                BinaryUtil.WriteU64(blob.Bytes, at, ulong.MaxValue);
                BinaryUtil.WriteU64(blob.Bytes, at + 8, ulong.MaxValue);
                continue;
            }
            BinaryUtil.WriteU64(blob.Bytes, at, cursor);
            cursor += (ulong)lists[row]!.Length;
            BinaryUtil.WriteU64(blob.Bytes, at + 8, cursor);
        }
        blob.MarkChanged();
    }
}
