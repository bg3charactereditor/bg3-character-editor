using System.Text;

namespace Bg3Editor.Core;

/// <summary>
/// Patch 8 stores each character's spell book as a contiguous range of
/// 72-byte game.spell.v3.SpellData rows. The first field of each row points
/// at a 24-byte name record: string pointer, shared pointer, length, stamp.
/// Prepared actions and spells are 24-byte records in SpellBookPrepares.
/// Adding or removing a book row is refused: each row also points at
/// character-specific side records whose nested layout is not fully verified.
/// </summary>
public static class SpellBookStore
{
    public const string BookTable = "game.spell.v3.SpellBookComponent";
    public const string SpellDataTable = "game.spell.v3.SpellData";
    public const string PrepareTable = "game.spell.v0.SpellBookPrepares";
    private const int BookRowLength = 72;
    private const int NameRecordLength = 24;
    private const int PrepareLength = 24;

    public static bool CanRead(NewAgeBlob blob) =>
        blob.ByName.TryGetValue(BookTable, out var book) && book.RowLength == 16 && book.Owners != null
        && blob.ByName.TryGetValue(SpellDataTable, out var data) && data.RowLength == BookRowLength
        && blob.ByName.TryGetValue(PrepareTable, out var prepares) && prepares.RowLength == 80 && prepares.Owners != null;

    public static List<KnownSpell> Read(NewAgeBlob blob, int entity)
    {
        var spells = new List<KnownSpell>();
        if (!CanRead(blob) || !blob.TryOwnerRow(BookTable, entity, out int row))
            return spells;

        var spellData = blob.Require(SpellDataTable);
        ulong dataBegin = (ulong)(spellData.Start - NewAgeBlob.HeaderLength);
        ulong dataEnd = dataBegin + (ulong)(spellData.RowCount * spellData.RowLength);
        ulong begin = blob.ReadU64(BookTable, row, 0);
        ulong end = blob.ReadU64(BookTable, row, 8);
        if (begin == ulong.MaxValue || end <= begin) return spells;
        if ((end - begin) % BookRowLength != 0
            || begin < dataBegin || end > dataEnd
            || (begin - dataBegin) % BookRowLength != 0)
            throw new SaveFormatException("This character's spell book is not a verified SpellData range, so it was not read.");

        var prepared = new HashSet<string>(ReadPrepared(blob, entity), StringComparer.Ordinal);
        for (ulong at = begin; at + BookRowLength <= end; at += BookRowLength)
        {
            ulong nameAt = BinaryUtil.U64(blob.ReadData(at, 8), 0);
            string prototype = ReadNameRecord(blob, nameAt);
            if (prototype.Length == 0) continue;
            spells.Add(new KnownSpell
            {
                Prototype = prototype,
                Name = SpellNames.Display(prototype),
                Prepared = prepared.Contains(prototype)
            });
        }
        return spells;
    }

    public static List<string> ReadPrepared(NewAgeBlob blob, int entity)
    {
        var names = new List<string>();
        if (!blob.TryOwnerRow(PrepareTable, entity, out int row)) return names;
        ulong begin = blob.ReadU64(PrepareTable, row, 0);
        ulong end = blob.ReadU64(PrepareTable, row, 8);
        if (begin == ulong.MaxValue || end <= begin) return names;
        if ((end - begin) % PrepareLength != 0)
            throw new SaveFormatException("This character's prepared spell list could not be read.");
        for (ulong at = begin; at + PrepareLength <= end; at += PrepareLength)
        {
            var rec = blob.ReadData(at, PrepareLength);
            string name = ReadString(blob, BinaryUtil.U64(rec, 0), BinaryUtil.U32(rec, 8));
            if (name.Length > 0) names.Add(name);
        }
        return names;
    }

    public static void RefuseEdit()
    {
        throw new SaveFormatException(
            "Known spells can be viewed. Adding or removing a spell is refused because each spell record points at character-specific side records whose layout is not fully verified.");
    }

    private static string ReadNameRecord(NewAgeBlob blob, ulong at)
    {
        if (at + NameRecordLength > blob.DataSize) return "";
        var rec = blob.ReadData(at, NameRecordLength);
        ulong viewAt = BinaryUtil.U64(rec, 0);
        uint recordLength = BinaryUtil.U32(rec, 16);
        if (viewAt + 16 > blob.DataSize) return "";
        var view = blob.ReadData(viewAt, 16);
        uint viewLength = BinaryUtil.U32(view, 8);
        if (recordLength != 0 && viewLength != 0 && recordLength != viewLength) return "";
        uint length = viewLength != 0 ? viewLength : recordLength;
        return ReadString(blob, BinaryUtil.U64(view, 0), length);
    }

    private static string ReadString(NewAgeBlob blob, ulong pointer, uint length)
    {
        if (length == 0 || length > 120 || pointer >= blob.DataSize || length > blob.DataSize - pointer)
            return "";
        var bytes = blob.ReadData(pointer, (int)length);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] < 32 || bytes[i] > 126) return "";
        }
        return Encoding.ASCII.GetString(bytes);
    }
}
