using System.Text;

namespace Bg3Editor.Core;

/// <summary>
/// A pointer-free text form of a character's level-up records, used to compare the editor's output with a
/// game-made save byte for byte. Every stored byte is included except pointer values (followed instead) and
/// the padding bytes the game leaves uninitialised (BaseSelector 12-15 and 28-31, SelectorMeta 45-47,
/// class entry 36-39, StringView slot 12-15).
/// </summary>
public static class LevelUpCanonical
{
    public static List<string> Lines(NewAgeBlob blob, int entity)
    {
        var lines = new List<string>();
        foreach (var table in new[] { LevelUpRecords.ProgressionTable, LevelUpRecords.CreationTable })
        {
            if (!blob.TryOwnerRow(table, entity, out _)) { lines.Add(table + ": none"); continue; }
            var pointers = LevelUpRecords.RecordPointers(blob, table, entity);
            for (int i = 0; i < pointers.Count; i++)
            {
                var rec = blob.ReadData(pointers[i], LevelUpRecords.DataRowLength).ToArray();
                var sb = new StringBuilder();
                sb.Append(Short(table)).Append(" L").Append(i + 1).Append(' ').Append(Convert.ToHexString(rec, 0, 64));
                sb.Append(" tail=").Append(Pair(blob, rec, 80, p => "list" + Convert.ToHexString(blob.ReadData(p.b, (int)(p.e - p.b)).ToArray().Length > 0 ? new byte[] { (byte)((p.e - p.b) / 8) } : Array.Empty<byte>())));
                var ab = blob.ReadData(BitConverter.ToUInt64(rec, 64), 16).ToArray();
                sb.Append(" abilities=").Append(Pair(blob, ab, 0, p => Convert.ToHexString(blob.ReadData(p.b, (int)(p.e - p.b)).ToArray())));
                var sel = blob.ReadData(BitConverter.ToUInt64(rec, 72), LevelUpRecords.SelectorsRowLength).ToArray();
                for (int slot = 0; slot < 7; slot++)
                {
                    sb.Append(" s").Append(slot).Append('=');
                    sb.Append(Pair(blob, sel, slot * 16, p =>
                    {
                        var list = blob.ReadData(p.b, (int)(p.e - p.b)).ToArray();
                        var parts = new List<string>();
                        for (int k = 0; k < list.Length; k += 8) parts.Add(Selector(blob, BitConverter.ToUInt64(list, k)));
                        return "[" + string.Join(";", parts) + "]";
                    }));
                }
                lines.Add(sb.ToString());
            }
        }
        if (blob.TryOwnerRow(LevelUpRecords.ClassesTable, entity, out int cr))
        {
            ulong b = blob.ReadU64(LevelUpRecords.ClassesTable, cr, 0), e = blob.ReadU64(LevelUpRecords.ClassesTable, cr, 8);
            var bytes = blob.ReadData(b, (int)(e - b)).ToArray();
            for (int i = 0; i < bytes.Length; i += LevelUpRecords.ClassEntryLength)
                lines.Add("class " + Convert.ToHexString(bytes, i, 36));
        }
        if (blob.TryOwnerRow(LevelUpRecords.LevelTable, entity, out int lr))
            lines.Add("level " + blob.ReadU32(LevelUpRecords.LevelTable, lr, 0));
        return lines;
    }

    private static string Short(string table) => table.Contains("progression") ? "prog" : "cc";

    private static string Pair(NewAgeBlob blob, byte[] row, int at, Func<(ulong b, ulong e), string> follow)
    {
        ulong b = BitConverter.ToUInt64(row, at), e = BitConverter.ToUInt64(row, at + 8);
        if (b == ulong.MaxValue && e == ulong.MaxValue) return "FF";
        if (e < b || e - b > 4096) return "bad";
        return follow((b, e));
    }

    private static (NewAgeTable? Table, int Row) Locate(NewAgeBlob blob, ulong pointer)
    {
        if (pointer == 0 || pointer == ulong.MaxValue || pointer >= blob.DataSize) return (null, -1);
        int abs = NewAgeBlob.HeaderLength + (int)pointer;
        foreach (var t in blob.Tables)
        {
            if (t.RowLength <= 0 || t.RowCount == 0) continue;
            int start = t.Start, end = t.Start + t.RowLength * t.RowCount;
            if (abs >= start && abs < end && (abs - start) % t.RowLength == 0) return (t, (abs - start) / t.RowLength);
        }
        return (null, -1);
    }

    private static string Text(NewAgeBlob blob, ulong ptr, int len) =>
        len <= 0 ? "" : len > 512 ? "?" : Encoding.ASCII.GetString(blob.ReadData(ptr, len));

    private static string Selector(NewAgeBlob blob, ulong pointer)
    {
        var (t, row) = Locate(blob, pointer);
        if (t == null) return "?";
        var d = blob.Row(t.Name, row).ToArray();
        var sb = new StringBuilder(t.Name.Replace("game.character_creation.", "")).Append('{');
        sb.Append("base=").Append(Base(blob, BitConverter.ToUInt64(d, 0)));
        sb.Append(" list=").Append(Convert.ToHexString(d, 8, 16));
        for (int off = 24; off + 16 <= d.Length; off += 16)
        {
            sb.Append(" @").Append(off).Append('=');
            sb.Append(Pair(blob, d, off, p =>
            {
                var (st, first) = Locate(blob, p.b);
                if (st != null && st.Name.Contains("Slot", StringComparison.Ordinal))
                {
                    int n = (int)((p.e - p.b) / (ulong)st.RowLength);
                    var parts = new List<string>();
                    for (int k = 0; k < n; k++) parts.Add(Slot(blob, st, first + k));
                    return st.Name.Replace("game.character_creation.", "") + "[" + string.Join(",", parts) + "]";
                }
                return "side:" + Convert.ToHexString(blob.ReadData(p.b, (int)(p.e - p.b)).ToArray());
            }));
        }
        // SkillExpertiseSelector @40: 1 for SelectSkillsExpertise(list, n[, true]), 0 for the 'false' form (Knowledge
        // Domain). Bytes 41-47 are left uninitialised by the game.
        if (t.Name.EndsWith("SkillExpertiseSelector", StringComparison.Ordinal) && d.Length > 40) sb.Append(" flag=").Append(d[40]);
        return sb.Append('}').ToString();
    }

    private static string Slot(NewAgeBlob blob, NewAgeTable t, int row)
    {
        var d = blob.Row(t.Name, row).ToArray();
        if (t.Name.EndsWith("StringViewAddSlot", StringComparison.Ordinal))
            return "'" + Text(blob, BitConverter.ToUInt64(d, 0), BitConverter.ToInt32(d, 8)) + "'";
        if (t.Name.EndsWith("StringViewReplaceSlot", StringComparison.Ordinal))
            return "'" + Text(blob, BitConverter.ToUInt64(d, 0), BitConverter.ToInt32(d, 8)) + "'>'" + Text(blob, BitConverter.ToUInt64(d, 16), BitConverter.ToInt32(d, 24)) + "'";
        var (et, er) = Locate(blob, BitConverter.ToUInt64(d, 0));
        return et == null ? Convert.ToHexString(d) : "#" + blob.ReadU64(et.Name, er, 0);
    }

    private static string Base(NewAgeBlob blob, ulong pointer)
    {
        var (t, row) = Locate(blob, pointer);
        if (t == null) return "?";
        var d = blob.Row(t.Name, row).ToArray();
        return "{meta=" + Meta(blob, BitConverter.ToUInt64(d, 0)) + " b8=" + Convert.ToHexString(d, 8, 4)
            + " id='" + Text(blob, BitConverter.ToUInt64(d, 16), BitConverter.ToInt32(d, 24)) + "'}";
    }

    private static string Meta(NewAgeBlob blob, ulong pointer)
    {
        var (t, row) = Locate(blob, pointer);
        if (t == null) return "?";
        var d = blob.Row(t.Name, row).ToArray();
        var (ot, orow) = Locate(blob, BitConverter.ToUInt64(d, 0));
        string owner = ot == null ? "?" : blob.ReadU64(ot.Name, orow, 0).ToString();
        return "{type=" + owner + " " + Convert.ToHexString(d, 8, 32) + " lvl=" + BitConverter.ToUInt32(d, 40) + " mc=" + d[44] + "}";
    }
}
