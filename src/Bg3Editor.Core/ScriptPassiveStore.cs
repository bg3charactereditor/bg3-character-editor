using System.Text;

namespace Bg3Editor.Core;

/// <summary>
/// Patch 8 stores a console-granted passive in
/// game.passives.v0.ScriptPassivesComponent. Each owned row is a range of
/// 16-byte string views, and each view points at the passive name.
/// </summary>
public static class ScriptPassiveStore
{
    public const string Table = "game.passives.v0.ScriptPassivesComponent";
    private const int ViewLength = 16;

    public static bool TablePresent(NewAgeBlob blob) =>
        blob.ByName.TryGetValue(Table, out var table) && table.RowLength == ViewLength && table.Owners != null;

    public static List<string> Read(NewAgeBlob blob, int entity)
    {
        var names = new List<string>();
        if (!TablePresent(blob) || !blob.TryOwnerRow(Table, entity, out int row))
            return names;

        ulong begin = blob.ReadU64(Table, row, 0);
        ulong end = blob.ReadU64(Table, row, 8);
        if (end <= begin || (end - begin) % ViewLength != 0) return names;

        for (ulong at = begin; at + ViewLength <= end; at += ViewLength)
        {
            var view = blob.ReadData(at, ViewLength);
            ulong pointer = BinaryUtil.U64(view, 0);
            uint length = BinaryUtil.U32(view, 8);
            if (length == 0 || length > 120 || pointer > blob.DataSize || length > blob.DataSize - pointer)
                continue;
            string text = Encoding.UTF8.GetString(blob.ReadData(pointer, (int)length));
            if (!string.IsNullOrWhiteSpace(text)) names.Add(text);
        }
        return names;
    }

    public static void Add(NewAgeBlob blob, int entity, string passive, string characterName)
    {
        if (!IsPassiveName(passive))
            throw new SaveFormatException("A bonus feat's passive name could not be written.");
        if (!TablePresent(blob))
            throw new SaveFormatException("This save has no script passive list, so a bonus feat cannot be added.");

        var current = Read(blob, entity);
        if (current.Any(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase)))
            throw new SaveFormatException($"{characterName} already has the {FeatNames.Spaced(passive)} passive.");

        ulong viewAt = WriteView(blob, passive);
        if (blob.TryOwnerRow(Table, entity, out int row))
        {
            ulong begin = blob.ReadU64(Table, row, 0);
            ulong end = blob.ReadU64(Table, row, 8);
            byte[] views;
            if (end > begin && (end - begin) % ViewLength == 0)
            {
                var old = blob.ReadData(begin, (int)(end - begin)).ToArray();
                views = new byte[old.Length + ViewLength];
                old.CopyTo(views, 0);
                blob.ReadData(viewAt, ViewLength).CopyTo(views.AsSpan(old.Length));
            }
            else
            {
                views = blob.ReadData(viewAt, ViewLength).ToArray();
            }

            ulong rangeAt = blob.Append(views);
            WriteRange(blob, row, rangeAt, rangeAt + (ulong)views.Length);
        }
        else
        {
            var record = new byte[ViewLength];
            BinaryUtil.WriteU64(record, 0, viewAt);
            BinaryUtil.WriteU64(record, 8, viewAt + ViewLength);
            blob.AddRow(Table, entity, record);
        }

        if (!Read(blob, entity).Any(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase)))
            throw new SaveFormatException($"The {FeatNames.Spaced(passive)} passive was not stored, so the save was not kept.");
    }

    public static void Remove(NewAgeBlob blob, int entity, string passive, string characterName)
    {
        if (!TablePresent(blob) || !blob.TryOwnerRow(Table, entity, out int row))
            throw new SaveFormatException($"{characterName} has no script passive list.");

        var current = Read(blob, entity);
        if (!current.Any(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase)))
            throw new SaveFormatException($"{characterName} does not have the {PassiveNames.Display(passive)} passive.");

        ulong begin = blob.ReadU64(Table, row, 0);
        ulong end = blob.ReadU64(Table, row, 8);
        if (end <= begin || (end - begin) % ViewLength != 0)
            throw new SaveFormatException($"{characterName}'s script passive list could not be read, so it was left unchanged.");

        var kept = new List<byte>();
        for (ulong at = begin; at + ViewLength <= end; at += ViewLength)
        {
            var view = blob.ReadData(at, ViewLength).ToArray();
            ulong pointer = BinaryUtil.U64(view, 0);
            uint length = BinaryUtil.U32(view, 8);
            string text = "";
            if (length > 0 && length <= 120 && pointer <= blob.DataSize && length <= blob.DataSize - pointer)
                text = Encoding.UTF8.GetString(blob.ReadData(pointer, (int)length));
            if (text.Equals(passive, StringComparison.OrdinalIgnoreCase)) continue;
            kept.AddRange(view);
        }

        if (kept.Count == 0)
        {
            WriteRange(blob, row, ulong.MaxValue, ulong.MaxValue);
        }
        else
        {
            ulong rangeAt = blob.Append(kept.ToArray());
            WriteRange(blob, row, rangeAt, rangeAt + (ulong)kept.Count);
        }

        if (Read(blob, entity).Any(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase)))
            throw new SaveFormatException($"The {PassiveNames.Display(passive)} passive was still stored, so the save was not kept.");
    }

    private static ulong WriteView(NewAgeBlob blob, string passive)
    {
        byte[] text = Encoding.UTF8.GetBytes(passive + "\0");
        ulong textAt = blob.Append(text);
        var view = new byte[ViewLength];
        BinaryUtil.WriteU64(view, 0, textAt);
        BinaryUtil.WriteU32(view, 8, (uint)passive.Length);
        return blob.Append(view);
    }

    private static void WriteRange(NewAgeBlob blob, int row, ulong begin, ulong end)
    {
        var table = blob.Require(Table);
        int at = table.Start + row * table.RowLength;
        BinaryUtil.WriteU64(blob.Bytes, at, begin);
        BinaryUtil.WriteU64(blob.Bytes, at + 8, end);
        blob.MarkChanged();
    }

    private static bool IsPassiveName(string passive) =>
        passive.Length is > 0 and <= 80
        && char.IsLetter(passive[0])
        && passive.All(c => char.IsLetterOrDigit(c) || c == '_');
}
