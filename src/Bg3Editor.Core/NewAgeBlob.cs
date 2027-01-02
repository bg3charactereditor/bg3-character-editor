namespace Bg3Editor.Core;

public sealed class NewAgeTable
{
    public required string Name { get; init; }
    public required int RowLength { get; init; }
    public int RowCount { get; set; }
    public int Start { get; set; }
    public int Index { get; set; }
    public int OwnerMapOffset { get; set; } = -1;
    public int DirectoryOffset { get; set; }
    public int Capacity { get; set; }
    public int OwnerCapacity { get; set; }
    public int[]? Owners { get; set; }
    internal Dictionary<int, int>? OwnerLookup { get; set; }
    internal int[]? OwnerLookupSource { get; set; }
    /// <summary>
    /// v1.2.0: for each current row, the 8-byte field offsets whose value was past the end of the
    /// character data when the save was read (null when none). Such a value cannot be a file
    /// pointer, so no later move, insert or pack may rewrite it while it still holds that value
    /// (a field the editor writes again is handled normally). Rows added by an edit get null.
    /// </summary>
    internal List<(int Off, ulong Value)[]?>? LoadPlain { get; set; }
}

/// <summary>
/// The LSMF entity blob stored in Globals.lsf. Offsets inside rows are relative
/// to the start of the data section, which begins 48 bytes into the blob.
/// </summary>
public sealed partial class NewAgeBlob
{
    public const int HeaderLength = 48;
    private byte[] _bytes = Array.Empty<byte>();
    public byte[] Bytes
    {
        get => _bytes;
        private set => _bytes = value;
    }
    /// <summary>Logical blob length. The backing array can be larger while a batch is growing.</summary>
    public int BlobLength { get; private set; }

    /// <summary>
    /// The character block at the length the game reads. Growth can leave spare
    /// room in the backing array, and that spare is not part of the save.
    /// </summary>
    public byte[] WrittenBytes()
    {
        if (_bytes.Length != BlobLength)
            Array.Resize(ref _bytes, BlobLength);
        return _bytes;
    }

    public List<NewAgeTable> Tables { get; } = new();
    public Dictionary<string, NewAgeTable> ByName { get; } = new(StringComparer.Ordinal);
    public List<LarianGuid> Entities { get; } = new();
    public Dictionary<string, int> EntityIndex { get; } = new(StringComparer.OrdinalIgnoreCase);
    private bool[] _keyMask = Array.Empty<bool>();
    private bool[] _ownerMask = Array.Empty<bool>();
    private bool[] _textMask = Array.Empty<bool>();
    private bool[] _shortMask = Array.Empty<bool>();
    private bool[] _overlapMask = Array.Empty<bool>();
    private bool[] _exactMask = Array.Empty<bool>();
    private int _layoutStamp;
    private int _sidePointerStamp = -1;
    private List<(ulong Begin, ulong End)>? _sidePointerCache;
    private int _livePointerStamp = -1;
    private HashSet<ulong>? _livePointerCache;
    private int _deferRelocate;
    private readonly List<(ulong OldStart, ulong OldEnd, ulong NewStart, int RowLength)> _pendingMoves = new();
    private int _textRangeStamp = -1;
    private List<(ulong Begin, ulong End)>? _textRangeCache;
    private int _sideTextStamp = -1;
    private List<(ulong Begin, ulong End)>? _sideTextCache;
    private int _enumSiteStamp = -1;
    private HashSet<ulong>? _enumSiteCache;
    private int _knownSiteStamp = -1;
    private HashSet<ulong>? _knownSiteCache;
    private int _boundSiteStamp = -1;
    private HashSet<ulong>? _boundSiteCache;
    private int _plainSiteStamp = -1;
    private HashSet<ulong>? _plainSiteCache;
    private int _overlapStamp = -1;
    private int _knownMaskStamp = -1;
    private bool[] _knownMask = Array.Empty<bool>();
    private int _shortStamp = -1;
    private int _entityPointerStamp = -1;
    private List<(ulong Site, int Row)>? _entityPointerCache;
    private readonly List<(ulong Begin, ulong End)> _deadRanges = new();
    private bool[] _deadMask = Array.Empty<bool>();
    private int _deadMaskCount = -1;
    private readonly Dictionary<ulong, int> _sideCapacity = new();
    private Dictionary<string, ulong>? _referenceAt;
    private List<(ulong Site, int Row)>? _entitySites;
    private HashSet<ulong>? _entitySiteSet;
    private bool _entitySitesReady;

    public NewAgeBlob(byte[] bytes)
    {
        Bytes = bytes;
        BlobLength = bytes.Length;
        Parse();
        CaptureLoadPlain();
    }

    /// <summary>
    /// v1.2.0 root fix for silent value changes. While items are added the working block grows past
    /// the size the save had, and leftover table copies sit in that new range. A plain number in a
    /// table row (a runtime leftover, a packed flag word, an enum) that happened to land on a row of
    /// such a copy was treated as a pointer and rewritten by moves and by the packer
    /// (game.shapeshift.v6.State +504, game.shapeshift.v0.EAbility, game.hotbar.v2.Slot +40).
    /// In a save as the game wrote it, a value past the end of the data is never a pointer, so each
    /// such field is recorded here and treated as non-pointer for the life of this blob.
    /// The identifier table is skipped: it holds only identifiers and is never rewritten.
    /// </summary>
    private void CaptureLoadPlain()
    {
        ulong limit = DataSize;
        foreach (var table in Tables)
        {
            if (table.Name == "core.v0.EntityId" || table.RowLength < 8)
            {
                table.LoadPlain = null;
                continue;
            }
            var list = new List<(int Off, ulong Value)[]?>(table.RowCount);
            var offs = new List<(int Off, ulong Value)>();
            for (int row = 0; row < table.RowCount; row++)
            {
                offs.Clear();
                int at = table.Start + row * table.RowLength;
                for (int off = 0; off + 8 <= table.RowLength; off += 8)
                {
                    ulong value = BinaryUtil.U64(Bytes, at + off);
                    if (value != ulong.MaxValue && value > limit) offs.Add((off, value));
                }
                list.Add(offs.Count == 0 ? null : offs.ToArray());
            }
            table.LoadPlain = list;
        }
        _plainSiteCache = null;
        _plainSiteStamp = -1;
    }

    /// <summary>Copies the recorded non-pointer fields so a rebuilt blob can keep them.</summary>
    internal Dictionary<string, List<(int Off, ulong Value)[]?>> SnapshotLoadPlain()
    {
        var copy = new Dictionary<string, List<(int Off, ulong Value)[]?>>(StringComparer.Ordinal);
        foreach (var table in Tables)
            if (table.LoadPlain != null) copy[table.Name] = new List<(int Off, ulong Value)[]?>(table.LoadPlain);
        return copy;
    }

    /// <summary>
    /// Restores recorded non-pointer fields after the blob was rebuilt from bytes with the same rows
    /// (a pack or a batch checkpoint). Fields found past the end of the rebuilt data are kept too.
    /// </summary>
    internal void RestoreLoadPlain(Dictionary<string, List<(int Off, ulong Value)[]?>> saved)
    {
        foreach (var table in Tables)
        {
            if (!saved.TryGetValue(table.Name, out var old)) continue;
            var fresh = table.LoadPlain;
            var merged = new List<(int Off, ulong Value)[]?>(table.RowCount);
            for (int row = 0; row < table.RowCount; row++)
            {
                var a = row < old.Count ? old[row] : null;
                var b = fresh != null && row < fresh.Count ? fresh[row] : null;
                if (a == null) merged.Add(b);
                else if (b == null) merged.Add(a);
                else merged.Add(a.Concat(b.Where(f => !a.Any(e => e.Off == f.Off))).OrderBy(x => x.Off).ToArray());
            }
            table.LoadPlain = merged;
        }
        _plainSiteCache = null;
        _plainSiteStamp = -1;
    }

    public static NewAgeBlob FromGlobals(LsfDocument globals)
    {
        var root = globals.FindRoot("NewAge")
            ?? throw new SaveFormatException("This save has no character data block.");
        var attr = globals.FindAttribute(root, "NewAge")
            ?? throw new SaveFormatException("This save has no character data block.");
        return new NewAgeBlob(attr.Value);
    }

    public NewAgeTable Require(string name) =>
        ByName.TryGetValue(name, out var table)
            ? table
            : throw new SaveFormatException($"This save is missing the '{name}' character table.");

    public int OwnerRow(string tableName, int entityIndex)
    {
        var table = Require(tableName);
        if (table.Owners == null)
            throw new SaveFormatException($"The '{tableName}' table has no owner list.");
        if (!TryOwnerRow(table, entityIndex, out int row))
            throw new SaveFormatException($"A character is missing data in '{tableName}'.");
        return row;
    }

    public bool TryOwnerRow(string tableName, int entityIndex, out int row)
    {
        row = -1;
        if (!ByName.TryGetValue(tableName, out var table) || table.Owners == null) return false;
        return TryOwnerRow(table, entityIndex, out row);
    }

    private static bool TryOwnerRow(NewAgeTable table, int entityIndex, out int row)
    {
        row = -1;
        if (table.Owners == null) return false;
        if (table.OwnerLookup == null || !ReferenceEquals(table.OwnerLookupSource, table.Owners))
        {
            var lookup = new Dictionary<int, int>(table.Owners.Length);
            for (int i = 0; i < table.Owners.Length; i++)
                lookup.TryAdd(table.Owners[i], i);
            table.OwnerLookup = lookup;
            table.OwnerLookupSource = table.Owners;
        }
        return table.OwnerLookup.TryGetValue(entityIndex, out row);
    }

    public Span<byte> Row(string tableName, int row)
    {
        var table = Require(tableName);
        if (row < 0 || row >= table.RowCount)
            throw new SaveFormatException($"Row {row} is outside '{tableName}'.");
        return Bytes.AsSpan(table.Start + row * table.RowLength, table.RowLength);
    }

    public uint ReadU32(string tableName, int row, int offset) =>
        BinaryUtil.U32(Row(tableName, row), offset);

    public void WriteU32(string tableName, int row, int offset, uint value)
    {
        BinaryUtil.WriteU32(Row(tableName, row), offset, value);
        MarkChanged();
    }

    public ulong ReadU64(string tableName, int row, int offset) =>
        BinaryUtil.U64(Row(tableName, row), offset);

    public int DataOffset(ulong relative)
    {
        if (relative > int.MaxValue) throw new SaveFormatException("A character-data offset is too large.");
        int absolute = HeaderLength + (int)relative;
        if (absolute < HeaderLength || absolute > BlobLength)
            throw new SaveFormatException("A character-data offset is outside the save.");
        return absolute;
    }

    public void RefreshChecksum()
    {
        ulong hash = Checksums.NewAge(Bytes.AsSpan(HeaderLength, BlobLength - HeaderLength));
        BinaryUtil.WriteU64(Bytes, 8, hash);
    }

    public void VerifyChecksum()
    {
        ulong stored = BinaryUtil.U64(Bytes, 8);
        ulong computed = Checksums.NewAge(Bytes.AsSpan(HeaderLength, BlobLength - HeaderLength));
        if (stored != computed)
            throw new SaveFormatException("This save's character data checksum does not match, so it was left unchanged.");
    }

    private void Parse()
    {
        _deadRanges.Clear();
        _deadMaskCount = -1;
        _sideCapacity.Clear();
        _referenceAt = null;
        DropEntitySites();
        InvalidatePointerIndex();
        BlobLength = Bytes.Length;
        if (BlobLength < HeaderLength || Bytes[0] != (byte)'L' || Bytes[1] != (byte)'S' || Bytes[2] != (byte)'M' || Bytes[3] != (byte)'F')
            throw new SaveFormatException("The character data block is not in the expected format.");
        if (Bytes[4] != 1 || Bytes[5] != 1 || Bytes[6] != 0 || Bytes[7] != 8)
            throw new SaveFormatException("This save's character data version is not supported.");

        ulong dataSize = BinaryUtil.U64(Bytes, 16);
        ulong directorySize = BinaryUtil.U64(Bytes, 24);
        uint nameSize = BinaryUtil.U32(Bytes, 32);
        ushort tableCount = BinaryUtil.U16(Bytes, 36);
        if (HeaderLength + dataSize + directorySize != (ulong)BlobLength)
            throw new SaveFormatException("The character data block size does not add up.");
        if (nameSize + (ulong)tableCount * 48 != directorySize)
            throw new SaveFormatException("The character data directory is damaged.");

        int namesAt = HeaderLength + (int)dataSize;
        int recordsAt = namesAt + (int)nameSize;
        for (int i = 0; i < tableCount; i++)
        {
            int at = recordsAt + i * 48;
            ulong nameOffset = BinaryUtil.U64(Bytes, at);
            uint nameLength = BinaryUtil.U32(Bytes, at + 8);
            if (nameOffset + nameLength > nameSize)
                throw new SaveFormatException("A character table name is out of range.");
            string name = System.Text.Encoding.UTF8.GetString(Bytes, namesAt + (int)nameOffset, (int)nameLength);
            int rowLength = (int)BinaryUtil.U32(Bytes, at + 24);
            int rowCount = checked((int)BinaryUtil.U64(Bytes, at + 32));
            int start = DataOffset(BinaryUtil.U64(Bytes, at + 40));
            if (rowLength <= 0 || start + (long)rowCount * rowLength > HeaderLength + (long)dataSize)
                throw new SaveFormatException($"The '{name}' table runs past the character data.");

            var table = new NewAgeTable
            {
                Name = name,
                RowLength = rowLength,
                RowCount = rowCount,
                Start = start,
                Index = i,
                DirectoryOffset = at,
                Capacity = rowCount
            };
            Tables.Add(table);
            if (!ByName.TryAdd(name, table))
                throw new SaveFormatException($"The character data lists '{name}' twice.");
        }

        var level = Require("core.v0.Level");
        if (level.RowCount != 1 || level.RowLength != 32)
            throw new SaveFormatException("The character data level table has an unexpected shape.");

        ulong entityStart = BinaryUtil.U64(Bytes, level.Start);
        ulong entityEnd = BinaryUtil.U64(Bytes, level.Start + 8);
        ulong mapStart = BinaryUtil.U64(Bytes, level.Start + 16);
        ulong mapEnd = BinaryUtil.U64(Bytes, level.Start + 24);
        if (entityEnd < entityStart || (entityEnd - entityStart) % 16 != 0)
            throw new SaveFormatException("The character entity list is damaged.");

        int entityBytes = DataOffset(entityStart);
        int entityCount = (int)((entityEnd - entityStart) / 16);
        for (int i = 0; i < entityCount; i++)
        {
            var guid = new LarianGuid(Bytes.AsSpan(entityBytes + i * 16, 16).ToArray());
            Entities.Add(guid);
            EntityIndex[guid.ToText()] = i;
        }

        if (mapEnd < mapStart || (mapEnd - mapStart) % 32 != 0)
            throw new SaveFormatException("The character owner map is damaged.");
        int slots = (int)((mapEnd - mapStart) / 32);
        int mapAt = DataOffset(mapStart);
        for (int slot = 0; slot < slots; slot++)
        {
            int at = mapAt + slot * 32;
            ulong begin = BinaryUtil.U64(Bytes, at);
            if (begin == ulong.MaxValue) continue;
            ulong end = BinaryUtil.U64(Bytes, at + 8);
            int tableIndex = checked((int)BinaryUtil.U64(Bytes, at + 16));
            int count = checked((int)BinaryUtil.U64(Bytes, at + 24));
            if (tableIndex < 0 || tableIndex >= Tables.Count)
                throw new SaveFormatException("The owner map names a missing table.");
            var table = Tables[tableIndex];
            if (count != table.RowCount || end < begin || (end - begin) != (ulong)count * 4)
                throw new SaveFormatException($"The owner list for '{table.Name}' does not match its rows.");
            int ownersAt = DataOffset(begin);
            var owners = new int[count];
            for (int i = 0; i < count; i++)
            {
                owners[i] = (int)BinaryUtil.U32(Bytes, ownersAt + i * 4);
                if (owners[i] < 0 || owners[i] >= entityCount)
                    throw new SaveFormatException($"'{table.Name}' has a row with no matching character.");
            }
            table.Owners = owners;
            table.OwnerCapacity = count;
            table.OwnerMapOffset = at;
        }

        VerifyChecksum();
    }

    public ulong DataSize => BinaryUtil.U64(Bytes, 16);

    public ulong Append(ReadOnlySpan<byte> data)
    {
        int pad = (int)((8 - (DataSize % 8)) % 8);
        ulong at = DataSize + (ulong)pad;
        int oldData = (int)DataSize;
        int tail = BlobLength - HeaderLength - oldData;
        int needed = BlobLength + pad + data.Length;
        EnsureBlobCapacity(needed);
        Bytes.AsSpan(HeaderLength + oldData, tail).CopyTo(Bytes.AsSpan(HeaderLength + oldData + pad + data.Length));
        if (pad > 0) Bytes.AsSpan(HeaderLength + oldData, pad).Clear();
        data.CopyTo(Bytes.AsSpan(HeaderLength + oldData + pad));
        BlobLength = needed;
        BinaryUtil.WriteU64(Bytes, 16, at + (ulong)data.Length);
        ShiftDirectory(pad + data.Length);
        MarkChanged();
        return at;
    }

    /// <summary>
    /// Appends bytes to a side array, reusing spare room when the array was
    /// already grown. The old copy is left behind only when the array moves.
    /// </summary>
    public (ulong Begin, ulong End) GrowSideArray(ulong begin, ulong end, ReadOnlySpan<byte> extra)
    {
        FlushDeferredRelocate();
        int live = begin == ulong.MaxValue || end <= begin ? 0 : checked((int)(end - begin));
        if (live > 0
            && _sideCapacity.TryGetValue(begin, out int capacity)
            && live + extra.Length <= capacity
            && begin + (ulong)capacity <= DataSize)
        {
            extra.CopyTo(Bytes.AsSpan(DataOffset(begin + (ulong)live), extra.Length));
            RememberRangeSites(begin + (ulong)live, begin + (ulong)(live + extra.Length));
            AbsorbEntitySites(begin + (ulong)live, extra.Length);
            MarkChanged();
            return (begin, begin + (ulong)(live + extra.Length));
        }

        int newCapacity = Math.Max(live + extra.Length, Math.Max(16, live * 2));
        var copy = new byte[newCapacity];
        if (live > 0)
            Bytes.AsSpan(DataOffset(begin), live).CopyTo(copy);
        extra.CopyTo(copy.AsSpan(live));
        ulong moved = Append(copy);
        if (live > 0)
        {
            int dead = _sideCapacity.TryGetValue(begin, out int oldCapacity) ? Math.Max(live, oldCapacity) : live;
            _deadRanges.Add((begin, begin + (ulong)dead));
            _deadMaskCount = -1;
            _sideCapacity.Remove(begin);
        }
        _sideCapacity[moved] = newCapacity;
        if (live > 0) RemapEntitySites(begin, begin + (ulong)live, moved);
        RememberRangeSites(moved, moved + (ulong)(live + extra.Length));
        AbsorbEntitySites(moved, live + extra.Length);
        return (moved, moved + (ulong)(live + extra.Length));
    }

    private void EnsureBlobCapacity(int needed)
    {
        if (Bytes.Length >= needed) return;
        int capacity = Math.Max(Bytes.Length, 1024);
        while (capacity < needed)
            capacity = checked(capacity * 2);
        Array.Resize(ref _bytes, capacity);
    }

    /// <summary>
    /// Inserts bytes into the side-data pools and rewrites every pointer and
    /// display-name offset that named a byte at or after the insertion point.
    /// </summary>
    public ulong Insert(ulong at, ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return at;
        if (at > DataSize)
            throw new SaveFormatException("A string could not be placed in the save's text pools.");

        int oldData = checked((int)DataSize);
        int added = data.Length;
        using (SaveTrace.Measure("insert: flush"))
            FlushDeferredRelocate();
        var mP = SaveTrace.Measure("insert: shift pointers");
        var pointers = CollectShiftPointers(at, (ulong)oldData);
        mP.Dispose();
        var mB = SaveTrace.Measure("insert: shift bounds");
        var bounds = CollectShiftBounds(at);
        mB.Dispose();
        var mH = SaveTrace.Measure("insert: shift handles");
        var handles = CollectShiftHandles(at, (ulong)oldData);
        mH.Dispose();
        var mS = SaveTrace.Measure("insert: apply");

        int tail = BlobLength - HeaderLength - oldData;
        int needed = BlobLength + added;
        EnsureBlobCapacity(needed);
        Bytes.AsSpan(HeaderLength + (int)at, oldData - (int)at + tail).CopyTo(Bytes.AsSpan(HeaderLength + (int)at + added));
        data.CopyTo(Bytes.AsSpan(HeaderLength + (int)at));
        BlobLength = needed;
        BinaryUtil.WriteU64(Bytes, 16, (ulong)(oldData + added));
        ShiftDirectory(added);
        ShiftMovedTables(at, (ulong)added);
        ShiftDeadRanges(at, (ulong)added);
        ShiftSideCapacity(at, (ulong)added);
        ShiftEntitySites(at, (ulong)added);
        InvalidatePointerIndex();

        foreach (var (site, value) in pointers)
        {
            ulong newSite = site >= at ? site + (ulong)added : site;
            BinaryUtil.WriteU64(Bytes, HeaderLength + (int)newSite, value + (ulong)added);
        }
        foreach (var (site, begin, end) in bounds)
        {
            ulong newSite = site >= at ? site + (ulong)added : site;
            ulong newBegin = begin >= at ? begin + (ulong)added : begin;
            ulong newEnd = end > at ? end + (ulong)added : end;
            BinaryUtil.WriteU64(Bytes, HeaderLength + (int)newSite, newBegin);
            BinaryUtil.WriteU64(Bytes, HeaderLength + (int)newSite + 8, newEnd);
        }
        var rewritten = pointers.Select(pointer => pointer.Site).ToHashSet();
        foreach (var (site, value, length) in handles)
        {
            if (length == 8 && rewritten.Contains(site)) continue;
            ulong newSite = site >= at ? site + (ulong)added : site;
            ulong moved = value + (ulong)added;
            for (int i = 0; i < length; i++)
                Bytes[HeaderLength + (int)newSite + i] = (byte)(moved >> (8 * i));
        }
        MarkChanged();
        mS.Dispose();
        return at;
    }

    private void ShiftMovedTables(ulong at, ulong added)
    {
        foreach (var table in Tables)
        {
            ulong start = (ulong)(table.Start - HeaderLength);
            if (start >= at)
            {
                start += added;
                table.Start = DataOffset(start);
                BinaryUtil.WriteU64(Bytes, table.DirectoryOffset + 40, start);
            }
            if (table.OwnerMapOffset >= 0 && (ulong)(table.OwnerMapOffset - HeaderLength) >= at)
                table.OwnerMapOffset += (int)added;
        }
    }

    private List<(ulong Site, ulong Value)> CollectShiftPointers(ulong at, ulong oldEnd)
    {
        var m1 = SaveTrace.Measure("sp: bound sites"); var bounds = ArrayBoundSites(); m1.Dispose();
        var m2 = SaveTrace.Measure("sp: plain sites"); var plain = NonPointerSites(); m2.Dispose();
        var m3 = SaveTrace.Measure("sp: overlap mask"); var overlap = OverlapSkipMask(); m3.Dispose();
        var m4 = SaveTrace.Measure("sp: short mask"); var shorts = ShortTableMask(); m4.Dispose();
        var m5 = SaveTrace.Measure("sp: known sites"); var known = KnownPointerSites(); m5.Dispose();
        var m6 = SaveTrace.Measure("sp: known mask"); var knownMask = PointerByteMask(known); m6.Dispose();
        var m7 = SaveTrace.Measure("sp: scan");
        var sites = new List<(ulong Site, ulong Value)>();
        // v1.0.2: a flat seen-mask replaces a hash set, and the pointer value is
        // range-checked before the slower table and mask tests. Every test is a
        // pure read, so the result is identical (tests compare it with the old scan).
        var seen = new bool[oldEnd + 8];
        var tableRanges = Tables.Select(table => ((ulong)(table.Start - HeaderLength), (ulong)(table.Start - HeaderLength) + (ulong)(table.RowCount * table.RowLength))).ToArray();
        bool InTable(ulong site)
        {
            foreach (var (start, end) in tableRanges)
                if (site >= start && site + 8 <= end) return true;
            return false;
        }

        void Consider(ulong site)
        {
            if (site + 8 > oldEnd || seen[site]) return;
            seen[site] = true;
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            if (value < at || value > oldEnd) return;
            if (bounds.Contains(site) || plain.Contains(site)) return;
            // A table field is a pointer even when a false text match covers its bytes.
            // Skipping it leaves the begin pointer behind while the end pointer moves.
            if (!InTable(site) && OverlapsMask(overlap, (int)site)) return;
            // Flag tables are one byte wide and often start off the 8-byte grid.
            // An aligned window that overlaps one of those bytes is not a pointer.
            if (OverlapsMask(shorts, (int)site)) return;
            // An 8-byte window that only overlaps a real pointer is not itself a pointer.
            if (!known.Contains(site) && OverlapsMask(knownMask, (int)site)) return;
            // An end pointer is exclusive, so a range that runs to the end of the
            // character block stores DataSize. That end still has to move when
            // bytes are inserted in front of the record (checked above).
            sites.Add((site, value));
        }

        // A previous insert can leave the tail off an 8-byte boundary. Table
        // fields and side records are still found from their own starts.
        int length = (int)oldEnd;
        var dead = DeadMask();
        for (int i = 0; i + 8 <= length; i += 8)
        {
            if (i < dead.Length && dead[i]) continue;
            Consider((ulong)i);
        }
        foreach (ulong site in LivePointerSites())
            Consider(site);
        foreach (var (begin, end) in SideRecordRanges())
        {
            for (ulong site = begin; site + 8 <= end; site += 8)
                Consider(site);
        }
        foreach (var (begin, end) in SidePointerRanges())
        {
            for (ulong site = begin; site + 8 <= end; site += 8)
                Consider(site);
        }
        m7.Dispose();
        return sites;
    }

    /// <summary>The v1.0.1 pointer scan, kept so tests can confirm the faster scan finds exactly the same pointers.</summary>
    internal List<(ulong Site, ulong Value)> CollectShiftPointersForTest(ulong at, ulong oldEnd) => CollectShiftPointers(at, oldEnd);

    internal List<(ulong Site, ulong Value)> CollectShiftPointersReference(ulong at, ulong oldEnd)
    {
        var bounds = ArrayBoundSites();
        var plain = NonPointerSites();
        var overlap = OverlapSkipMask();
        var shorts = ShortTableMask();
        var known = KnownPointerSites();
        var knownMask = PointerByteMask(known);
        var sites = new List<(ulong Site, ulong Value)>();
        var seen = new HashSet<ulong>();

        void Consider(ulong site)
        {
            if (site + 8 > oldEnd || !seen.Add(site)) return;
            if (bounds.Contains(site) || plain.Contains(site)) return;
            // A table field is a pointer even when a false text match covers its bytes.
            // Skipping it leaves the begin pointer behind while the end pointer moves.
            if (!IsTableField(site) && OverlapsMask(overlap, (int)site)) return;
            // Flag tables are one byte wide and often start off the 8-byte grid.
            // An aligned window that overlaps one of those bytes is not a pointer.
            if (OverlapsMask(shorts, (int)site)) return;
            // An 8-byte window that only overlaps a real pointer is not itself a pointer.
            if (!known.Contains(site) && OverlapsMask(knownMask, (int)site)) return;
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            // An end pointer is exclusive, so a range that runs to the end of the
            // character block stores DataSize. That end still has to move when
            // bytes are inserted in front of the record.
            if (value < at || value > oldEnd) return;
            sites.Add((site, value));
        }

        // A previous insert can leave the tail off an 8-byte boundary. Table
        // fields and side records are still found from their own starts.
        int length = (int)oldEnd;
        var dead = DeadMask();
        for (int i = 0; i + 8 <= length; i += 8)
        {
            if (i < dead.Length && dead[i]) continue;
            Consider((ulong)i);
        }
        foreach (ulong site in LivePointerSites())
            Consider(site);
        foreach (var (begin, end) in SideRecordRanges())
        {
            for (ulong site = begin; site + 8 <= end; site += 8)
                Consider(site);
        }
        foreach (var (begin, end) in SidePointerRanges())
        {
            for (ulong site = begin; site + 8 <= end; site += 8)
                Consider(site);
        }
        return sites;
    }

    private List<(ulong Begin, ulong End)> SideRecordRanges()
    {
        var ranges = new List<(ulong Begin, ulong End)>(TextRanges());
        if (ByName.TryGetValue("game.icons.v2.Component", out var icons))
        {
            for (int row = 0; row < icons.RowCount; row++)
            {
                var data = Row(icons.Name, row);
                if (data.Length < 16) continue;
                ulong begin = BinaryUtil.U64(data, 0);
                ulong end = BinaryUtil.U64(data, 8);
                if (end > begin && end <= DataSize && end - begin <= 200)
                    ranges.Add((begin, end));
            }
        }
        if (ByName.TryGetValue("game.display_names.v2.Component", out var names))
        {
            for (int row = 0; row < names.RowCount; row++)
            {
                var data = Row(names.Name, row);
                if (data.Length < 16) continue;
                ulong begin = BinaryUtil.U64(data, 0);
                ulong end = BinaryUtil.U64(data, 8);
                if (end > begin && end <= DataSize && end - begin <= 200)
                    ranges.Add((begin, end));
            }
        }
        // Inventory owner lists are identifier pointers in side data. A text
        // insert can leave those lists off the 8-byte grid, and the aligned
        // scan then misses them when the identifier table is rebuilt.
        AddArrayRanges(ranges, "game.inventory.v0.OwnerComponent", 0);
        return ranges;
    }

    private void AddArrayRanges(List<(ulong Begin, ulong End)> ranges, string tableName, int offset)
    {
        if (!ByName.TryGetValue(tableName, out var table) || table.RowLength < offset + 16) return;
        for (int row = 0; row < table.RowCount; row++)
        {
            var data = Row(tableName, row);
            ulong begin = BinaryUtil.U64(data, offset);
            ulong end = BinaryUtil.U64(data, offset + 8);
            if (begin == ulong.MaxValue || end <= begin || end > DataSize) continue;
            ranges.Add((begin, end));
        }
    }

    /// <summary>
    /// Side arrays and the records they point at. A text-pool insert can leave
    /// these off the 8-byte grid, so pointer sites have to be counted from each
    /// range's own start. Nested records, including party snapshots, are followed
    /// from the pointers stored in those arrays.
    /// </summary>
    internal List<(ulong Begin, ulong End)> SidePointerRanges()
    {
        if (_sidePointerCache != null && _sidePointerStamp == _layoutStamp)
            return _sidePointerCache;
        using var sideTrace = SaveTrace.Measure("side pointer ranges");

        var level = Require("core.v0.Level");
        ulong sideStart = BinaryUtil.U64(Bytes, level.Start + 24);
        var ranges = new List<(ulong Begin, ulong End)>();
        var starts = new SortedSet<ulong>();
        int size = checked((int)DataSize);
        var blocked = new bool[size];
        MarkMask(blocked, TableRanges());
        var textRanges = TextRanges();
        MarkMask(blocked, textRanges);
        var covered = new bool[size];

        // A passive name is stored without its terminator, and the terminator is added to its text range when the
        // next byte is 0. When the name sits right before the list that points at it, and that list's own pointer
        // starts with a 0 byte (the pointer is a multiple of 256), that 0 byte is the pointer, not a terminator.
        // Such a one-byte overlap does not make the list text.
        bool OnlyLeadingTerminatorOverlap(ulong begin, ulong end)
        {
            if (begin >= (ulong)size || Bytes[HeaderLength + (int)begin] != 0) return false;
            for (ulong at = begin; at < end && at < (ulong)size; at++)
            {
                if (!blocked[at]) continue;
                if (at != begin) return false;
            }
            bool terminator = false;
            foreach (var (tb, te) in textRanges)
            {
                if (te <= begin || tb >= end) continue;
                if (te != begin + 1 || tb >= begin) return false;
                terminator = true;
            }
            return terminator;
        }

        void Consider(ulong begin, ulong end)
        {
            if (begin == ulong.MaxValue || end <= begin || end > DataSize || begin < sideStart) return;
            if (end - begin > 250000) return;
            if (MaskOverlaps(blocked, begin, end) && !OnlyLeadingTerminatorOverlap(begin, end)) return;
            if (!starts.Add(begin)) return;
            ranges.Add((begin, end));
            MarkMask(covered, begin, end);
        }

        foreach (var table in Tables)
        {
            if (table.Name == "core.v0.EntityId" || table.RowLength < 16) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                var data = Row(table.Name, row);
                for (int off = 0; off + 16 <= data.Length; off += 8)
                    Consider(BinaryUtil.U64(data, off), BinaryUtil.U64(data, off + 8));
            }
        }
        if (ByName.TryGetValue("game.inventory.v4.DataComponent", out var inventoryData) && inventoryData.RowLength >= 8)
        {
            for (int row = 0; row < inventoryData.RowCount; row++)
            {
                ulong pointer = BinaryUtil.U64(Row(inventoryData.Name, row), 0);
                Consider(pointer, pointer + 8);
            }
        }

        for (int pass = 0; pass < 6; pass++)
        {
            int before = ranges.Count;
            var targets = new List<ulong>();
            foreach (var (begin, end) in ranges)
            {
                for (ulong site = begin; site + 8 <= end && site + 8 <= DataSize; site += 8)
                {
                    ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
                    if (value < sideStart || value + 8 > DataSize || starts.Contains(value)) continue;
                    if (value < (ulong)size && (blocked[value] || covered[value])) continue;
                    targets.Add(value);
                }
            }
            foreach (ulong target in targets.Distinct().OrderBy(value => value))
            {
                ulong end = NextRangeStart(starts, target, DataSize);
                if (end <= target) continue;
                if (end - target > 256) end = target + 256;
                if (end > DataSize) end = DataSize;
                Consider(target, end);
            }
            if (ranges.Count == before) break;
        }

        _sidePointerCache = ranges;
        _sidePointerStamp = _layoutStamp;
        return ranges;
    }

    /// <summary>
    /// Drops cached side-range data after a pointer or table write.
    /// </summary>
    public void MarkChanged()
    {
        _layoutStamp++;
        _sidePointerCache = null;
        _livePointerCache = null;
        _textRangeCache = null;
        _enumSiteCache = null;
        _knownSiteCache = null;
        _overlapStamp = -1;
        _knownMaskStamp = -1;
        _shortStamp = -1;
        _entityPointerStamp = -1;
        _entityPointerCache = null;
    }

    /// <summary>
    /// Pointer-site indexes stay valid while rows are written in place. A move,
    /// insert, or pack rebuilds them.
    /// </summary>
    private void InvalidatePointerIndex()
    {
        _livePointerCache = null;
        _knownSiteCache = null;
        _knownMaskStamp = -1;
        _livePointerStamp = -1;
        _knownSiteStamp = -1;
        _boundSiteCache = null;
        _plainSiteCache = null;
        _boundSiteStamp = -1;
        _plainSiteStamp = -1;
    }

    private void RememberRowSites(NewAgeTable table, int row)
    {
        if (_knownSiteCache == null && _livePointerCache == null) return;
        ulong start = (ulong)(table.Start - HeaderLength) + (ulong)(row * table.RowLength);
        for (int off = 0; off + 8 <= table.RowLength; off += 8)
        {
            ulong site = start + (ulong)off;
            _livePointerCache?.Add(site);
            _knownSiteCache?.Add(site);
            MarkKnownBytes(site);
        }
    }

    private void RememberRangeSites(ulong begin, ulong end)
    {
        if (_knownSiteCache == null && _livePointerCache == null) return;
        for (ulong site = begin; site + 8 <= end && site + 8 <= DataSize; site += 8)
        {
            _livePointerCache?.Add(site);
            _knownSiteCache?.Add(site);
            MarkKnownBytes(site);
        }
    }

    private void MarkKnownBytes(ulong site)
    {
        if (_knownMaskStamp < 0 || _knownMask.Length != (int)DataSize) return;
        int from = (int)site;
        int to = (int)Math.Min(DataSize, site + 8);
        for (int i = from; i < to && i < _knownMask.Length; i++)
            _knownMask[i] = true;
    }

    private bool[] DeadMask()
    {
        int size = checked((int)DataSize);
        if (_deadMaskCount == _deadRanges.Count && _deadMask.Length == size)
            return _deadMask;
        if (_deadMask.Length != size) _deadMask = new bool[size];
        else Array.Clear(_deadMask);
        foreach (var (begin, end) in _deadRanges)
            MarkMask(_deadMask, begin, end);
        _deadMaskCount = _deadRanges.Count;
        return _deadMask;
    }

    private void ShiftSideCapacity(ulong at, ulong added)
    {
        if (_sideCapacity.Count == 0) return;
        var moved = new Dictionary<ulong, int>(_sideCapacity.Count);
        foreach (var pair in _sideCapacity)
            moved[pair.Key >= at ? pair.Key + added : pair.Key] = pair.Value;
        _sideCapacity.Clear();
        foreach (var pair in moved)
            _sideCapacity[pair.Key] = pair.Value;
    }

    private void ShiftDeadRanges(ulong at, ulong added)
    {
        for (int i = 0; i < _deadRanges.Count; i++)
        {
            var (begin, end) = _deadRanges[i];
            if (begin >= at) begin += added;
            if (end > at) end += added;
            _deadRanges[i] = (begin, end);
        }
        _deadMaskCount = -1;
    }

    private static void MarkMask(bool[] mask, List<(ulong Begin, ulong End)> ranges)
    {
        foreach (var (begin, end) in ranges)
            MarkMask(mask, begin, end);
    }

    private static void MarkMask(bool[] mask, ulong begin, ulong end)
    {
        if (end <= begin || begin >= (ulong)mask.Length) return;
        int from = (int)begin;
        int to = (int)Math.Min(end, (ulong)mask.Length);
        for (int i = from; i < to; i++)
            mask[i] = true;
    }

    private static bool MaskOverlaps(bool[] mask, ulong begin, ulong end)
    {
        if (end <= begin || begin >= (ulong)mask.Length) return false;
        int from = (int)begin;
        int to = (int)Math.Min(end, (ulong)mask.Length);
        for (int i = from; i < to; i++)
        {
            if (mask[i]) return true;
        }
        return false;
    }

    /// <summary>
    /// Every identifier reference in a table row or a side record, keyed by the
    /// structure that holds it. The key stays the same when the blob is packed.
    /// </summary>
    public Dictionary<string, string> IdentifierReferences()
    {
        var references = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in IdentifierReferenceRows())
            references[pair.Key] = pair.Value.Guid;
        return references;
    }

    /// <summary>
    /// Identifier references together with the identifier-table row each pointer
    /// names. Duplicate GUIDs can hide a stale pointer, so the row is kept too.
    /// </summary>
    public Dictionary<string, (string Guid, int Row)> IdentifierReferenceRows()
    {
        var ids = Require("core.v0.EntityId");
        ulong idStart = (ulong)(ids.Start - HeaderLength);
        ulong idEnd = idStart + (ulong)ids.RowCount * 16;
        var plain = NonPointerSites();
        var text = TextMask();
        var references = new Dictionary<string, (string Guid, int Row)>(StringComparer.Ordinal);

        void Consider(string key, ulong site)
        {
            if (site + 8 > DataSize || plain.Contains(site)) return;
            if (!IsTableField(site) && OverlapsMask(text, (int)site)) return;
            ulong pointer = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            if (pointer < idStart || pointer >= idEnd || (pointer - idStart) % 16 != 0) return;
            int row = (int)((pointer - idStart) / 16);
            references[key] = (new LarianGuid(Row(ids.Name, row).ToArray()).ToText(), row);
        }

        foreach (var table in Tables)
        {
            if (table.Name is "core.v0.EntityId" or "core.v0.Level" || table.RowLength < 8) continue;
            ulong start = (ulong)(table.Start - HeaderLength);
            for (int row = 0; row < table.RowCount; row++)
            {
                string owner = table.Owners == null ? "#" + row : Entities[table.Owners[row]].ToText();
                for (int off = 0; off + 8 <= table.RowLength; off += 8)
                    Consider($"row|{table.Name}|{owner}|{off}", start + (ulong)(row * table.RowLength + off));
            }
        }

        var ranges = SidePointerRanges();
        var owners = SideRangeOwners(ranges);
        foreach (var (begin, end) in ranges)
        {
            if (!owners.TryGetValue(begin, out string? owner)) owner = "side";
            for (ulong site = begin; site + 8 <= end && site + 8 <= DataSize; site += 8)
                Consider($"side|{owner}|{site - begin}", site);
        }
        return references;
    }

    /// <summary>
    /// Heap begin/end pairs named by component tables, keyed so the same pair
    /// can be found again after the save is packed.
    /// </summary>
    public Dictionary<string, (ulong Length, ulong Align, byte[] Bytes)> HeapPairs()
    {
        var level = Require("core.v0.Level");
        ulong mapEnd = BinaryUtil.U64(Bytes, level.Start + 24);
        var pairs = new Dictionary<string, (ulong Length, ulong Align, byte[] Bytes)>(StringComparer.Ordinal);
        var real = SidePointerRanges().Select(range => range.Begin).ToHashSet();
        foreach (var table in Tables)
        {
            if (table.Name is "core.v0.EntityId" or "core.v0.Level" || table.RowLength < 16) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                string owner = table.Owners == null ? "#" + row : Entities[table.Owners[row]].ToText();
                var data = Row(table.Name, row);
                for (int off = 0; off + 16 <= data.Length; off += 8)
                {
                    ulong begin = BinaryUtil.U64(data, off);
                    ulong end = BinaryUtil.U64(data, off + 8);
                    if (begin == ulong.MaxValue || end <= begin || end > DataSize || begin < mapEnd) continue;
                    if (end - begin > 250000) continue;
                    // An end pointer followed by the next field can look like a
                    // range. Real pairs start on a 16-byte field, except the
                    // character-creation stat span at offset 72.
                    if (off % 16 != 0 && !(table.Name == "game.character_creation.v1.CharacterCreationStatsComponent" && off == 72)) continue;
                    if (!real.Contains(begin)) continue;
                    string key = $"{table.Name}|{row}|{owner}|{off}";
                    pairs[key] = (end - begin, begin % 8, ReadData(begin, (int)(end - begin)).ToArray());
                }
            }
        }
        return pairs;
    }

    private Dictionary<ulong, string> SideRangeOwners(List<(ulong Begin, ulong End)> ranges)
    {
        var owners = new Dictionary<ulong, string>();
        var byBegin = ranges.ToDictionary(range => range.Begin, range => range);
        var ends = ranges.Select(range => range.End).ToHashSet();
        // A stack stores an item-list begin and end. When that list is packed
        // immediately before another array, the end pointer equals the next
        // array's begin. The end pointer does not own the next array.
        AssignSideOwners(owners, byBegin, ends, requireEnd: true);
        AssignSideOwners(owners, byBegin, ends, requireEnd: false);

        for (int pass = 0; pass < 6; pass++)
        {
            int before = owners.Count;
            foreach (var (begin, end) in ranges)
            {
                if (!owners.TryGetValue(begin, out string? parent)) continue;
                int slot = 0;
                for (ulong site = begin; site + 8 <= end && site + 8 <= DataSize; site += 8, slot++)
                {
                    ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
                    if (!byBegin.ContainsKey(value) || owners.ContainsKey(value)) continue;
                    owners[value] = parent + "|" + slot;
                }
            }
            if (owners.Count == before) break;
        }
        return owners;
    }

    private void AssignSideOwners(
        Dictionary<ulong, string> owners,
        Dictionary<ulong, (ulong Begin, ulong End)> byBegin,
        HashSet<ulong> ends,
        bool requireEnd)
    {
        foreach (var table in Tables)
        {
            if (table.RowLength < 16) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                string owner = table.Owners == null ? "#" + row : Entities[table.Owners[row]].ToText();
                var data = Row(table.Name, row);
                for (int off = 0; off + 16 <= data.Length; off += 8)
                {
                    ulong begin = BinaryUtil.U64(data, off);
                    if (!byBegin.TryGetValue(begin, out var range) || owners.ContainsKey(begin)) continue;
                    ulong next = BinaryUtil.U64(data, off + 8);
                    bool paired = next == range.End;
                    if (requireEnd && !paired) continue;
                    if (!requireEnd && !paired && ends.Contains(begin)) continue;
                    owners[begin] = $"{table.Name}|{owner}|{off}";
                }
            }
        }
    }

    /// <summary>
    /// True when an 8-byte window sits inside a component table. Those fields
    /// stay pointers even if a text scan mistakes their bytes for a string.
    /// </summary>
    private bool IsTableField(ulong site)
    {
        foreach (var table in Tables)
        {
            ulong start = (ulong)(table.Start - HeaderLength);
            ulong end = start + (ulong)(table.RowCount * table.RowLength);
            if (site >= start && site + 8 <= end) return true;
        }
        return false;
    }

    private List<(ulong Begin, ulong End)> TableRanges()
    {
        var ranges = new List<(ulong Begin, ulong End)>();
        foreach (var table in Tables)
        {
            ulong start = (ulong)(table.Start - HeaderLength);
            ulong end = start + (ulong)(table.RowCount * table.RowLength);
            if (end > start) ranges.Add((start, end));
        }
        return ranges;
    }

    private static bool OverlapsRanges(List<(ulong Begin, ulong End)> ranges, ulong begin, ulong end)
    {
        foreach (var range in ranges)
        {
            if (begin < range.End && end > range.Begin) return true;
        }
        return false;
    }

    private static bool InsideRanges(List<(ulong Begin, ulong End)> ranges, ulong site)
    {
        foreach (var range in ranges)
        {
            if (site >= range.Begin && site < range.End) return true;
        }
        return false;
    }

    private static ulong NextRangeStart(SortedSet<ulong> starts, ulong target, ulong dataSize)
    {
        foreach (ulong start in starts)
        {
            if (start > target) return start;
        }
        return dataSize;
    }

    private List<(ulong Site, ulong Begin, ulong End)> CollectShiftBounds(ulong at)
    {
        var moved = new List<(ulong Site, ulong Begin, ulong End)>();
        foreach (ulong site in BoundPairs(ArrayBoundSites()))
        {
            if (site + 16 > DataSize) continue;
            ulong begin = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            ulong end = BinaryUtil.U64(Bytes, HeaderLength + (int)site + 8);
            if (begin == ulong.MaxValue || end < begin) continue;
            if (begin < at && end <= at) continue;
            moved.Add((site, begin, end));
        }
        foreach (var table in Tables)
        {
            if (table.OwnerMapOffset < 0) continue;
            ulong site = (ulong)(table.OwnerMapOffset - HeaderLength);
            if (site + 16 > DataSize) continue;
            ulong begin = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            ulong end = BinaryUtil.U64(Bytes, HeaderLength + (int)site + 8);
            if (begin == ulong.MaxValue || end < begin) continue;
            if (begin < at && end <= at) continue;
            moved.Add((site, begin, end));
        }
        return moved;
    }

    private List<(ulong Site, ulong Value, int Length)> CollectShiftHandles(ulong at, ulong oldEnd)
    {
        var handles = new List<(ulong Site, ulong Value, int Length)>();
        if (!ByName.TryGetValue("game.display_names.v2.Component", out var table)) return handles;
        for (int row = 0; row < table.RowCount; row++)
        {
            var data = Row(table.Name, row);
            if (data.Length < 16) continue;
            ulong begin = BinaryUtil.U64(data, 0);
            ulong end = BinaryUtil.U64(data, 8);
            if (end < begin + 32 || end - begin > 200) continue;
            var record = ReadData(begin, (int)(end - begin));
            for (int off = 0; off + 32 <= record.Length; off += 32)
            {
                ulong ptr = BinaryUtil.U64(record, off);
                uint len = BinaryUtil.U32(record, off + 8);
                if (len is not (6 or 7 or 8) || ptr + len > oldEnd) continue;
                ulong value = 0;
                var bytes = ReadData(ptr, (int)len);
                for (int i = 0; i < (int)len; i++) value |= (ulong)bytes[i] << (8 * i);
                if (value < at || value >= oldEnd) continue;
                handles.Add((ptr, value, (int)len));
            }
        }
        return handles;
    }

    public ulong AddEntity(LarianGuid id)
    {
        VerifyEntityLayout();
        FlushDeferredRelocate();
        var ids = Require("core.v0.EntityId");
        int index = Entities.Count;
        EnsureTableRoom(ids, ids.RowCount + 1);
        ids = Require("core.v0.EntityId");
        ulong idStart = (ulong)(ids.Start - HeaderLength);
        ulong oldEnd = idStart + (ulong)ids.RowCount * 16;
        int tailRows = ids.RowCount - index;
        if (tailRows > 0)
        {
            Bytes.AsSpan(ids.Start + index * 16, tailRows * 16)
                .CopyTo(Bytes.AsSpan(ids.Start + (index + 1) * 16));
        }
        id.Bytes.CopyTo(Bytes, ids.Start + index * 16);
        ids.RowCount += 1;
        BinaryUtil.WriteU64(Bytes, ids.DirectoryOffset + 32, (ulong)ids.RowCount);
        var level = Require("core.v0.Level");
        BinaryUtil.WriteU64(Bytes, level.Start + 8, idStart + (ulong)(index + 1) * 16);
        MarkChanged();
        RewriteShiftedReferences(idStart + (ulong)index * 16, oldEnd);
        Entities.Add(id);
        EntityIndex[id.ToText()] = index;
        ShiftRememberedReferences(idStart + (ulong)index * 16, 16);
        RememberReference(id, idStart + (ulong)index * 16);
        VerifyEntityLayout();
        return (ulong)index;
    }

    public ulong EnsureReference(LarianGuid id)
    {
        var found = FindReference(id);
        if (found != null) return found.Value;
        VerifyEntityLayout();
        FlushDeferredRelocate();
        var ids = Require("core.v0.EntityId");
        EnsureTableRoom(ids, ids.RowCount + 1);
        ids = Require("core.v0.EntityId");
        ulong at = (ulong)(ids.Start - HeaderLength) + (ulong)ids.RowCount * 16;
        id.Bytes.CopyTo(Bytes, ids.Start + ids.RowCount * 16);
        ids.RowCount += 1;
        BinaryUtil.WriteU64(Bytes, ids.DirectoryOffset + 32, (ulong)ids.RowCount);
        RememberReference(id, at);
        MarkChanged();
        VerifyEntityLayout();
        return at;
    }

    public ulong? FindReference(LarianGuid id)
    {
        var ids = Require("core.v0.EntityId");
        ulong start = (ulong)(ids.Start - HeaderLength);
        if (_referenceAt != null && _referenceAt.TryGetValue(id.ToText(), out ulong cached)
            && cached >= start && cached + 16 <= start + (ulong)ids.RowCount * 16
            && Row(ids.Name, (int)((cached - start) / 16)).SequenceEqual(id.Bytes))
            return cached;

        for (int row = 0; row < ids.RowCount; row++)
        {
            if (!Row(ids.Name, row).SequenceEqual(id.Bytes)) continue;
            ulong at = start + (ulong)(row * 16);
            RememberReference(id, at);
            return at;
        }
        return null;
    }

    private void RememberReference(LarianGuid id, ulong at)
    {
        _referenceAt ??= new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        _referenceAt[id.ToText()] = at;
    }

    private void ShiftRememberedReferences(ulong from, ulong delta)
    {
        if (_referenceAt == null) return;
        foreach (var key in _referenceAt.Keys.ToList())
        {
            if (_referenceAt[key] >= from)
                _referenceAt[key] += delta;
        }
    }

    private void RewriteShiftedReferences(ulong from, ulong oldEnd)
    {
        foreach (var (site, _) in CollectEntityIdPointers())
        {
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            if (value >= from && value < oldEnd)
                BinaryUtil.WriteU64(Bytes, HeaderLength + (int)site, value + 16);
        }
    }

    private void EnsureTableRoom(NewAgeTable table, int neededRows)
    {
        if (table.Capacity >= neededRows && table.Capacity > 0) return;
        int newCapacity = Math.Max(neededRows, Math.Max(8, Math.Max(table.Capacity, table.RowCount) * 2));
        int live = table.RowCount * table.RowLength;
        var copy = new byte[checked(newCapacity * table.RowLength)];
        if (live > 0)
            Buffer.BlockCopy(Bytes, table.Start, copy, 0, live);
        ulong oldStart = (ulong)(table.Start - HeaderLength);
        ulong oldEnd = oldStart + (ulong)live;
        // Collect identifier pointers before the table moves. A generic relocate
        // would treat small owner-map indexes as pointers into this table.
        var entityPointers = table.Name == "core.v0.EntityId" ? CollectEntityIdPointers() : null;
        ulong newStart = Append(copy);
        table.Start = DataOffset(newStart);
        table.Capacity = newCapacity;
        BinaryUtil.WriteU64(Bytes, table.DirectoryOffset + 40, newStart);
        if (live > 0)
        {
            _deadRanges.Add((oldStart, oldEnd));
            _deadMaskCount = -1;
            if (entityPointers != null)
            {
                ulong delta = newStart - oldStart;
                foreach (var (site, _) in entityPointers)
                {
                    ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
                    if (value >= oldStart && value < oldEnd)
                        BinaryUtil.WriteU64(Bytes, HeaderLength + (int)site, value + delta);
                }
                var level = Require("core.v0.Level");
                ulong entityStart = BinaryUtil.U64(Bytes, level.Start);
                ulong entityEnd = BinaryUtil.U64(Bytes, level.Start + 8);
                if (entityStart >= oldStart && entityStart < oldEnd)
                    BinaryUtil.WriteU64(Bytes, level.Start, entityStart + delta);
                if (entityEnd > oldStart && entityEnd <= oldEnd)
                    BinaryUtil.WriteU64(Bytes, level.Start + 8, entityEnd + delta);
                _referenceAt = null;
            }
            else if (_deferRelocate > 0)
                _pendingMoves.Add((oldStart, oldEnd, newStart, table.RowLength));
            else
            {
                Relocate(oldStart, oldEnd, newStart, table.RowLength);
                RemapEntitySites(oldStart, oldEnd, newStart);
            }
        }
        else if (live > 0 && _deferRelocate == 0)
            RemapEntitySites(oldStart, oldEnd, newStart);
        InvalidatePointerIndex();
        MarkChanged();
    }

    private void EnsureOwnerRoom(NewAgeTable table, int needed)
    {
        if (table.Owners == null) return;
        if (table.OwnerCapacity >= needed && table.OwnerCapacity > 0) return;
        int live = table.Owners.Length;
        int newCapacity = Math.Max(needed, Math.Max(8, Math.Max(table.OwnerCapacity, live) * 2));
        var copy = new byte[newCapacity * 4];
        ulong oldBegin = BinaryUtil.U64(Bytes, table.OwnerMapOffset);
        ulong oldEnd = BinaryUtil.U64(Bytes, table.OwnerMapOffset + 8);
        if (live > 0 && oldBegin != ulong.MaxValue)
            Buffer.BlockCopy(Bytes, DataOffset(oldBegin), copy, 0, live * 4);
        ulong ownerAt = Append(copy);
        if (live > 0 && oldEnd > oldBegin && oldBegin != ulong.MaxValue)
        {
            _deadRanges.Add((oldBegin, oldEnd));
            _deadMaskCount = -1;
        }
        BinaryUtil.WriteU64(Bytes, table.OwnerMapOffset, ownerAt);
        BinaryUtil.WriteU64(Bytes, table.OwnerMapOffset + 8, ownerAt + (ulong)(live * 4));
        table.OwnerCapacity = newCapacity;
        InvalidatePointerIndex();
        MarkChanged();
    }

    /// <summary>
    /// The game stores the live entity list as the first rows of core.v0.EntityId.
    /// Every item, inventory, and owner reference points at a row in that table.
    /// </summary>
    public void VerifyEntityLayout()
    {
        var ids = Require("core.v0.EntityId");
        if (ids.RowLength != 16)
            throw new SaveFormatException("The save's identifier table has an unexpected shape.");
        var level = Require("core.v0.Level");
        ulong entityStart = BinaryUtil.U64(Bytes, level.Start);
        ulong entityEnd = BinaryUtil.U64(Bytes, level.Start + 8);
        ulong idStart = (ulong)(ids.Start - HeaderLength);
        if (entityStart != idStart || entityEnd != idStart + (ulong)Entities.Count * 16)
            throw new SaveFormatException("The save's entity list is not the start of its identifier table, so the save was not kept.");
        if (ids.RowCount < Entities.Count)
            throw new SaveFormatException("The save's identifier table is shorter than its entity list, so the save was not kept.");
        for (int i = 0; i < Entities.Count; i++)
        {
            if (!Row(ids.Name, i).SequenceEqual(Entities[i].Bytes))
                throw new SaveFormatException("The save's entity list does not match its identifier table, so the save was not kept.");
        }

        // A batch leaves pointer rewrites deferred until the next read. The
        // packed layout check scans every reference once the batch is written.
        if (_deferRelocate > 0 || _pendingMoves.Count > 0) return;

        ulong idEnd = idStart + (ulong)ids.RowCount * 16;
        foreach (var (site, _) in CollectEntityIdPointers())
        {
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            if (value < idStart || value >= idEnd || (value - idStart) % 16 != 0)
                throw new SaveFormatException("An item reference points outside the identifier table, so the save was not kept.");
        }
    }

    private List<byte[]> ReadEntityIdRows()
    {
        var ids = Require("core.v0.EntityId");
        var rows = new List<byte[]>(ids.RowCount);
        for (int row = 0; row < ids.RowCount; row++)
            rows.Add(Row(ids.Name, row).ToArray());
        return rows;
    }

    private void RewriteEntityIds(List<byte[]> rows, int entityCount, int[] map)
    {
        var pointers = CollectEntityIdPointers();
        var bytes = new byte[rows.Count * 16];
        for (int row = 0; row < rows.Count; row++)
            rows[row].CopyTo(bytes, row * 16);
        var idsBefore = Require("core.v0.EntityId");
        ulong oldIdStart = (ulong)(idsBefore.Start - HeaderLength);
        ulong oldIdEnd = oldIdStart + (ulong)(idsBefore.RowCount * idsBefore.RowLength);
        ulong at = Append(bytes);
        if (oldIdEnd > oldIdStart)
            _deadRanges.Add((oldIdStart, oldIdEnd));

        var ids = Require("core.v0.EntityId");
        ids.Start = DataOffset(at);
        ids.RowCount = rows.Count;
        ids.Capacity = rows.Count;
        BinaryUtil.WriteU64(Bytes, ids.DirectoryOffset + 32, (ulong)rows.Count);
        BinaryUtil.WriteU64(Bytes, ids.DirectoryOffset + 40, at);

        var level = Require("core.v0.Level");
        BinaryUtil.WriteU64(Bytes, level.Start, at);
        BinaryUtil.WriteU64(Bytes, level.Start + 8, at + (ulong)entityCount * 16);

        foreach (var (site, oldRow) in pointers)
        {
            if (oldRow < 0 || oldRow >= map.Length || map[oldRow] < 0)
                throw new SaveFormatException("A removed item is still referenced, so the save was not kept.");
            BinaryUtil.WriteU64(Bytes, HeaderLength + (int)site, at + (ulong)map[oldRow] * 16);
        }
        _referenceAt = null;
        DropEntitySites();
        InvalidatePointerIndex();
        MarkChanged();
    }

    private List<(ulong Site, int Row)> CollectEntityIdPointers()
    {
        FlushDeferredRelocate();
        if (_entitySitesReady && _entitySites != null && RefreshEntitySiteRows(_entitySites))
            return _entitySites;
        if (_entityPointerCache != null && _entityPointerStamp == _layoutStamp)
            return _entityPointerCache;
        using var _ = SaveTrace.Measure("entity pointer scan");
        using var scanTrace = SaveTrace.Measure("entity pointer scan body");
        var ids = Require("core.v0.EntityId");
        ulong idStart = (ulong)(ids.Start - HeaderLength);
        ulong idEnd = idStart + (ulong)ids.RowCount * 16;
        var level = Require("core.v0.Level");
        ulong levelStart = (ulong)(level.Start - HeaderLength);
        ulong mapStart = BinaryUtil.U64(Bytes, level.Start + 16);
        ulong mapEnd = BinaryUtil.U64(Bytes, level.Start + 24);
        var bounds = ArrayBoundSites();
        var keys = FillMask(ref _keyMask, ContainerKeyRanges());
        var owners = FillMask(ref _ownerMask, OwnerArrayRanges());
        var plain = NonPointerSites();
        var text = TextMask();
        var shorts = ShortTableMask();
        var known = KnownPointerSites();
        var knownMask = PointerByteMask(known);
        var sites = new List<(ulong Site, int Row)>();
        void Consider(ulong site)
        {
            int i = (int)site;
            if (site >= levelStart && site < levelStart + 32) return;
            if (site >= mapStart && site < mapEnd) return;
            if (bounds.Contains(site)) return;
            if (!IsTableField(site))
            {
                if (OverlapsMask(keys, i)) return;
                if (OverlapsMask(owners, i)) return;
                if (OverlapsMask(text, i)) return;
            }
            if (OverlapsMask(shorts, i)) return;
            if (plain.Contains(site)) return;
            if (!known.Contains(site) && OverlapsMask(knownMask, i)) return;
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + i);
            if (value < idStart || value >= idEnd || (value - idStart) % 16 != 0) return;
            sites.Add((site, (int)((value - idStart) / 16)));
        }

        foreach (ulong site in EnumeratePointerSites())
            Consider(site);
        _entityPointerCache = sites;
        _entityPointerStamp = _layoutStamp;
        _entitySites = sites;
        _entitySiteSet = sites.Select(site => site.Site).ToHashSet();
        _entitySitesReady = true;
        return sites;
    }

    private bool RefreshEntitySiteRows(List<(ulong Site, int Row)> sites)
    {
        var ids = Require("core.v0.EntityId");
        ulong idStart = (ulong)(ids.Start - HeaderLength);
        ulong idEnd = idStart + (ulong)ids.RowCount * 16;
        for (int i = 0; i < sites.Count; i++)
        {
            ulong site = sites[i].Site;
            if (site + 8 > DataSize) return false;
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            if (value < idStart || value >= idEnd || (value - idStart) % 16 != 0) return false;
            sites[i] = (site, (int)((value - idStart) / 16));
        }
        return true;
    }

    private void DropEntitySites()
    {
        _entitySitesReady = false;
        _entitySites = null;
        _entitySiteSet = null;
    }

    private void RemapEntitySites(ulong oldStart, ulong oldEnd, ulong newStart)
    {
        if (!_entitySitesReady || _entitySites == null) return;
        for (int i = 0; i < _entitySites.Count; i++)
        {
            ulong site = _entitySites[i].Site;
            if (site >= oldStart && site < oldEnd)
                _entitySites[i] = (newStart + (site - oldStart), _entitySites[i].Row);
        }
        RebuildEntitySiteSet();
    }

    private void ShiftEntitySites(ulong at, ulong added)
    {
        if (!_entitySitesReady || _entitySites == null) return;
        for (int i = 0; i < _entitySites.Count; i++)
        {
            if (_entitySites[i].Site >= at)
                _entitySites[i] = (_entitySites[i].Site + added, _entitySites[i].Row);
        }
        RebuildEntitySiteSet();
    }

    private void RebuildEntitySiteSet()
    {
        if (_entitySites == null)
        {
            _entitySiteSet = null;
            return;
        }
        _entitySiteSet = _entitySites.Select(site => site.Site).ToHashSet();
    }

    private void AbsorbEntitySites(ulong begin, int length)
    {
        if (!_entitySitesReady || _entitySites == null || length < 8) return;
        var ids = Require("core.v0.EntityId");
        ulong idStart = (ulong)(ids.Start - HeaderLength);
        ulong idEnd = idStart + (ulong)ids.RowCount * 16;
        var bounds = ArrayBoundSites();
        var plain = NonPointerSites();
        ulong limit = Math.Min(DataSize, begin + (ulong)length);
        for (ulong site = begin; site + 8 <= limit; site += 8)
        {
            if (bounds.Contains(site) || plain.Contains(site)) continue;
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            if (value < idStart || value >= idEnd || (value - idStart) % 16 != 0) continue;
            if (_entitySiteSet != null && !_entitySiteSet.Add(site)) continue;
            _entitySites.Add((site, (int)((value - idStart) / 16)));
        }
    }

    /// <summary>
    /// Pointer fields are 8 bytes wide, but a pool insert can leave later side
    /// data off an 8-byte boundary. Sites are taken from table rows and from
    /// each side record's own start, as well as from the aligned scan.
    /// </summary>
    private HashSet<ulong> EnumeratePointerSites()
    {
        if (_enumSiteCache != null && _enumSiteStamp == _layoutStamp)
            return _enumSiteCache;
        var sites = new HashSet<ulong>();
        int length = (int)DataSize;
        var dead = DeadMask();
        for (int i = 0; i + 8 <= length; i += 8)
        {
            if (i < dead.Length && dead[i]) continue;
            sites.Add((ulong)i);
        }
        foreach (ulong site in LivePointerSites())
        {
            if (site + 8 <= DataSize) sites.Add(site);
        }
        foreach (var (begin, end) in SideRecordRanges())
        {
            for (ulong site = begin; site + 8 <= end && site + 8 <= DataSize; site += 8)
                sites.Add(site);
        }
        foreach (var (begin, end) in SidePointerRanges())
        {
            for (ulong site = begin; site + 8 <= end && site + 8 <= DataSize; site += 8)
                sites.Add(site);
        }
        _enumSiteCache = sites;
        _enumSiteStamp = _layoutStamp;
        return sites;
    }

    public void AddRow(string tableName, int? owner, byte[] row)
    {
        var table = Require(tableName);
        if (row.Length != table.RowLength)
            throw new SaveFormatException($"A new '{tableName}' row has the wrong size.");
        if (table.Owners != null && owner == null)
            throw new SaveFormatException($"'{tableName}' needs an owner for a new row.");

        EnsureTableRoom(table, table.RowCount + 1);
        row.CopyTo(Bytes, table.Start + table.RowCount * table.RowLength);
        table.RowCount += 1;
        table.LoadPlain?.Add(null);
        BinaryUtil.WriteU64(Bytes, table.DirectoryOffset + 32, (ulong)table.RowCount);
        RememberRowSites(table, table.RowCount - 1);
        RememberAddedRowSites(table, table.RowCount - 1);
        AbsorbEntitySites((ulong)(table.Start - HeaderLength + (table.RowCount - 1) * table.RowLength), table.RowLength);

        if (table.Owners != null)
        {
            EnsureOwnerRoom(table, table.Owners.Length + 1);
            var previous = table.Owners;
            var owners = new int[previous.Length + 1];
            previous.CopyTo(owners, 0);
            owners[^1] = owner!.Value;
            ulong ownerBegin = BinaryUtil.U64(Bytes, table.OwnerMapOffset);
            BinaryUtil.WriteU32(Bytes, DataOffset(ownerBegin) + (owners.Length - 1) * 4, (uint)owner.Value);
            BinaryUtil.WriteU64(Bytes, table.OwnerMapOffset + 8, ownerBegin + (ulong)(owners.Length * 4));
            BinaryUtil.WriteU64(Bytes, table.OwnerMapOffset + 24, (ulong)owners.Length);
            var lookup = table.OwnerLookup;
            bool reuse = lookup != null && ReferenceEquals(table.OwnerLookupSource, previous);
            table.Owners = owners;
            if (reuse)
            {
                lookup!.TryAdd(owner.Value, owners.Length - 1);
                table.OwnerLookupSource = owners;
            }
            else
            {
                table.OwnerLookup = null;
            }
        }
        MarkChanged();
    }

    /// <summary>
    /// Drops this entity's row from a component table. Other entities keep their rows.
    /// </summary>
    public void DropOwnedRow(string tableName, int entityIndex)
    {
        if (!TryOwnerRow(tableName, entityIndex, out int row)) return;
        CompactTable(tableName, candidate => candidate != row);
    }

    public void WriteData(ulong relative, ReadOnlySpan<byte> data)
    {
        data.CopyTo(Bytes.AsSpan(DataOffset(relative), data.Length));
        MarkChanged();
    }

    public ReadOnlySpan<byte> ReadData(ulong relative, int length)
    {
        FlushDeferredRelocate();
        return Bytes.AsSpan(DataOffset(relative), length);
    }

    /// <summary>
    /// Holds table pointer rewrites until the next read. One item add moves
    /// dozens of tables, and rewriting every pointer after each row is the
    /// slow part of an add.
    /// </summary>
    public void BeginDeferredRelocate()
    {
        if (_deferRelocate == 0)
            FlushDeferredRelocate();
        _deferRelocate++;
    }

    public void EndDeferredRelocate()
    {
        if (_deferRelocate > 0)
            _deferRelocate--;
        if (_deferRelocate == 0)
            FlushDeferredRelocate();
    }

    public void FlushDeferredRelocate()
    {
        if (_pendingMoves.Count == 0) return;
        var moves = _pendingMoves.ToArray();
        _pendingMoves.Clear();
        RelocateMany(moves);
    }

    /// <summary>
    /// Drops rows from a table and points every remaining row pointer at the copy.
    /// A pointer that still names a dropped row is refused.
    /// </summary>
    public void CompactTable(string tableName, Func<int, bool> keep)
    {
        FlushDeferredRelocate();
        var table = Require(tableName);
        var kept = new List<int>();
        for (int row = 0; row < table.RowCount; row++)
        {
            if (keep(row)) kept.Add(row);
        }
        if (kept.Count == table.RowCount) return;

        ulong oldStart = (ulong)(table.Start - HeaderLength);
        var map = new Dictionary<ulong, ulong>();
        var dropped = new HashSet<ulong>();
        var copy = new byte[kept.Count * table.RowLength];
        for (int i = 0; i < kept.Count; i++)
        {
            Buffer.BlockCopy(Bytes, table.Start + kept[i] * table.RowLength, copy, i * table.RowLength, table.RowLength);
            map[oldStart + (ulong)(kept[i] * table.RowLength)] = 0; // filled after the copy is placed
        }
        for (int row = 0; row < table.RowCount; row++)
        {
            if (!keep(row))
                dropped.Add(oldStart + (ulong)(row * table.RowLength));
        }

        ulong newStart = kept.Count == 0 ? oldStart : Append(copy);
        for (int i = 0; i < kept.Count; i++)
            map[oldStart + (ulong)(kept[i] * table.RowLength)] = newStart + (ulong)(i * table.RowLength);

        RewriteRowPointers(map, dropped, table.RowLength, oldStart, oldStart + (ulong)(table.RowCount * table.RowLength), newStart,
            tableName == LevelUpRecords.CanLevelUpTable ? LevelUpArrayEndSites() : null);
        if (kept.Count > 0)
            table.Start = DataOffset(newStart);
        if (table.LoadPlain != null)
        {
            var oldPlain = table.LoadPlain;
            table.LoadPlain = kept.Select(row => row < oldPlain.Count ? oldPlain[row] : null).ToList();
        }
        table.RowCount = kept.Count;
        BinaryUtil.WriteU64(Bytes, table.DirectoryOffset + 32, (ulong)table.RowCount);
        if (kept.Count > 0)
            BinaryUtil.WriteU64(Bytes, table.DirectoryOffset + 40, newStart);
        table.Capacity = kept.Count;

        if (table.Owners != null)
        {
            var owners = kept.Select(row => table.Owners[row]).ToArray();
            WriteOwners(table, owners);
        }
        DropEntitySites();
        InvalidatePointerIndex();
        MarkChanged();
    }

    public void RemoveEntities(IReadOnlyCollection<int> remove)
    {
        if (remove.Count == 0) return;
        var drop = remove.ToHashSet();
        var map = new int[Entities.Count];
        var kept = new List<LarianGuid>();
        for (int i = 0; i < Entities.Count; i++)
        {
            if (drop.Contains(i))
            {
                map[i] = -1;
                continue;
            }
            map[i] = kept.Count;
            kept.Add(Entities[i]);
        }

        VerifyEntityLayout();
        var oldRows = ReadEntityIdRows();
        var newRows = new List<byte[]>();
        var rowMap = new int[oldRows.Count];
        for (int i = 0; i < Entities.Count; i++)
        {
            rowMap[i] = map[i];
            if (map[i] >= 0)
                newRows.Add(kept[map[i]].Bytes);
        }
        for (int row = Entities.Count; row < oldRows.Count; row++)
        {
            rowMap[row] = newRows.Count;
            newRows.Add(oldRows[row]);
        }
        RewriteEntityIds(newRows, kept.Count, rowMap);

        foreach (var table in Tables)
        {
            if (table.Owners == null) continue;
            var owners = new int[table.Owners.Length];
            for (int i = 0; i < table.Owners.Length; i++)
            {
                int next = map[table.Owners[i]];
                if (next < 0)
                    throw new SaveFormatException($"'{table.Name}' still belongs to an item that was removed.");
                owners[i] = next;
            }
            WriteOwners(table, owners);
        }

        Entities.Clear();
        Entities.AddRange(kept);
        EntityIndex.Clear();
        for (int i = 0; i < Entities.Count; i++)
            EntityIndex[Entities[i].ToText()] = i;
        VerifyEntityLayout();
    }

    public void ClearGuid(ulong relative, ReadOnlySpan<byte> guid)
    {
        var current = ReadData(relative, 16);
        if (!current.SequenceEqual(guid)) return;
        WriteData(relative, new byte[16]);
    }

    public List<(ulong Begin, ulong End)> OwnerArrayRanges()
    {
        var ranges = new List<(ulong Begin, ulong End)>();
        foreach (var table in Tables)
        {
            if (table.OwnerMapOffset < 0) continue;
            ulong begin = BinaryUtil.U64(Bytes, table.OwnerMapOffset);
            ulong end = BinaryUtil.U64(Bytes, table.OwnerMapOffset + 8);
            if (begin == ulong.MaxValue || end <= begin || end > DataSize) continue;
            ranges.Add((begin, end));
        }
        return ranges;
    }

    public List<(ulong Begin, ulong End)> ContainerKeyRanges()
    {
        var ranges = new List<(ulong Begin, ulong End)>();
        if (!ByName.TryGetValue("game.inventory.v1.ContainerComponent", out var table)) return ranges;
        for (int row = 0; row < table.RowCount; row++)
        {
            var data = Bytes.AsSpan(table.Start + row * table.RowLength, table.RowLength);
            if (data.Length < 16) continue;
            ulong begin = BinaryUtil.U64(data, 0);
            ulong end = BinaryUtil.U64(data, 8);
            if (begin == ulong.MaxValue || end <= begin || end > DataSize) continue;
            ranges.Add((begin, end));
        }
        return ranges;
    }

    private void WriteOwners(NewAgeTable table, int[] owners)
    {
        var ownerBytes = new byte[Math.Max(owners.Length, 1) * 4];
        for (int i = 0; i < owners.Length; i++)
            BinaryUtil.WriteU32(ownerBytes, i * 4, (uint)owners[i]);
        ulong ownerAt = Append(owners.Length == 0 ? Array.Empty<byte>() : ownerBytes.AsSpan(0, owners.Length * 4));
        BinaryUtil.WriteU64(Bytes, table.OwnerMapOffset, ownerAt);
        BinaryUtil.WriteU64(Bytes, table.OwnerMapOffset + 8, ownerAt + (ulong)(owners.Length * 4));
        BinaryUtil.WriteU64(Bytes, table.OwnerMapOffset + 24, (ulong)owners.Length);
        table.Owners = owners;
        table.OwnerCapacity = owners.Length;
        table.OwnerLookup = null;
        MarkChanged();
    }

    public HashSet<ulong> LivePointerSites()
    {
        if (_livePointerCache != null && _livePointerStamp == _layoutStamp)
            return _livePointerCache;
        var sites = new HashSet<ulong>();
        foreach (var table in Tables)
        {
            ulong start = (ulong)(table.Start - HeaderLength);
            for (int row = 0; row < table.RowCount; row++)
            {
                ulong rowAt = start + (ulong)(row * table.RowLength);
                for (int off = 0; off + 8 <= table.RowLength; off += 8)
                    sites.Add(rowAt + (ulong)off);
            }
            if (table.OwnerMapOffset >= 0)
            {
                ulong mapAt = (ulong)(table.OwnerMapOffset - HeaderLength);
                sites.Add(mapAt);
                sites.Add(mapAt + 8);
            }
        }

        if (ByName.TryGetValue("game.inventory.v1.ContainerComponent", out var containers))
        {
            for (int row = 0; row < containers.RowCount; row++)
            {
                var data = Row(containers.Name, row);
                AddArraySites(sites, BinaryUtil.U64(data, 16), BinaryUtil.U64(data, 24), 8);
            }
        }
        if (ByName.TryGetValue("game.inventory.v0.OwnerComponent", out var inventoryOwners))
        {
            for (int row = 0; row < inventoryOwners.RowCount; row++)
            {
                var data = Row(inventoryOwners.Name, row);
                AddArraySites(sites, BinaryUtil.U64(data, 0), BinaryUtil.U64(data, 8), 8);
            }
        }
        foreach (var name in new[]
        {
            "game.v0.IsCurrentOwnerComponent",
            "game.v0.IsLatestOwnerComponent",
            "game.v0.IsOriginalOwnerComponent"
        })
        {
            if (!ByName.TryGetValue(name, out var table)) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                var data = Row(name, row);
                AddArraySites(sites, BinaryUtil.U64(data, 0), BinaryUtil.U64(data, 8), 8);
            }
        }
        if (ByName.TryGetValue("game.inventory.v0.Stack", out var stacks))
        {
            for (int row = 0; row < stacks.RowCount; row++)
            {
                var data = Row(stacks.Name, row);
                AddArraySites(sites, BinaryUtil.U64(data, 0), BinaryUtil.U64(data, 8), 8);
            }
        }
        // Level-up rows point at arrays of record pointers. Those arrays sit in
        // side data and can move off the 8-byte grid when a text pool grows.
        foreach (var name in new[]
        {
            "game.progression.v3.LevelUpComponent",
            "game.character_creation.v3.LevelUpComponent"
        })
        {
            if (!ByName.TryGetValue(name, out var table)) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                var data = Row(name, row);
                AddArraySites(sites, BinaryUtil.U64(data, 0), BinaryUtil.U64(data, 8), 8);
            }
        }
        foreach (var (begin, end) in SidePointerRanges())
            AddArraySites(sites, begin, end, 8);
        _livePointerCache = sites;
        _livePointerStamp = _layoutStamp;
        return sites;
    }

    private void AddArraySites(HashSet<ulong> sites, ulong begin, ulong end, int width)
    {
        if (begin == ulong.MaxValue || end <= begin || end > DataSize) return;
        for (ulong at = begin; at + (ulong)width <= end; at += (ulong)width)
            sites.Add(at);
    }

    private string DescribeSite(ulong site)
    {
        string table = TableAt(site);
        if (table != "side data") return table;
        if (ByName.TryGetValue("game.inventory.v0.Stack", out var stacks))
        {
            for (int row = 0; row < stacks.RowCount; row++)
            {
                var data = Row(stacks.Name, row);
                if (InArray(site, BinaryUtil.U64(data, 0), BinaryUtil.U64(data, 8))) return "stack items " + row;
                if (InArray(site, BinaryUtil.U64(data, 16), BinaryUtil.U64(data, 24))) return "stack entries " + row;
            }
        }
        foreach (var name in new[] { "game.v0.IsCurrentOwnerComponent", "game.v0.IsLatestOwnerComponent", "game.v0.IsOriginalOwnerComponent" })
        {
            if (!ByName.TryGetValue(name, out var owners)) continue;
            for (int row = 0; row < owners.RowCount; row++)
            {
                var data = Row(name, row);
                if (InArray(site, BinaryUtil.U64(data, 0), BinaryUtil.U64(data, 8))) return name + " " + row;
            }
        }
        return "side data";
    }

    private static bool InArray(ulong site, ulong begin, ulong end) =>
        begin != ulong.MaxValue && site >= begin && site < end;

    private string TableAt(ulong site)
    {
        foreach (var table in Tables)
        {
            ulong start = (ulong)(table.Start - HeaderLength);
            ulong end = start + (ulong)(table.RowCount * table.RowLength);
            if (site >= start && site < end) return table.Name;
        }
        return "side data";
    }

    /// <summary>
    /// End offsets of the begin/end pairs in the level-up records, mapped to their begin offset. An end offset is one
    /// past its array, so it can equal the start of whatever was written right after the array (for example the
    /// CanLevelUpComponent table after a level-up moved it to the end). Such an end offset is not a pointer to that row.
    /// </summary>
    private Dictionary<ulong, ulong> LevelUpArrayEndSites()
    {
        var ends = new Dictionary<ulong, ulong>();
        void Add(string tableName, int offset)
        {
            if (!ByName.TryGetValue(tableName, out var table) || table.RowLength < offset + 16) return;
            ulong start = (ulong)(table.Start - HeaderLength);
            for (int row = 0; row < table.RowCount; row++)
            {
                ulong beginSite = start + (ulong)(row * table.RowLength + offset);
                ends[beginSite + 8] = BinaryUtil.U64(Bytes, HeaderLength + (int)beginSite);
            }
        }
        Add(LevelUpRecords.ClassesTable, 0);
        Add(LevelUpRecords.ProgressionTable, 0);
        Add(LevelUpRecords.CreationTable, 0);
        Add(LevelUpRecords.AbilitiesTable, 0);
        for (int off = 0; off < LevelUpRecords.SelectorsRowLength; off += 16)
            Add(LevelUpRecords.SelectorsTable, off);
        return ends;
    }

    private void RewriteRowPointers(Dictionary<ulong, ulong> map, HashSet<ulong> dropped, int rowLength, ulong oldStart, ulong oldEnd, ulong newStart,
        Dictionary<ulong, ulong>? arrayEnds = null)
    {
        bool EndOfArrayOutside(ulong site) =>
            arrayEnds != null && arrayEnds.TryGetValue(site, out ulong begin)
            && !(begin >= oldStart && begin < oldEnd);
        var bounds = ArrayBoundSites();
        var plain = NonPointerSites();
        var overlap = OverlapSkipMask();
        var shorts = ShortTableMask();
        var exact = ExactSkipMask(bounds, plain, oldStart, oldEnd, newStart);
        var known = KnownPointerSites();
        var knownMask = PointerByteMask(known);
        foreach (ulong site in EnumeratePointerSites())
        {
            int i = (int)site;
            if (exact[i] || OverlapsMask(shorts, i) || plain.Contains(site)) continue;
            if (!IsTableField(site) && OverlapsMask(overlap, i)) continue;
            if (!known.Contains(site) && OverlapsMask(knownMask, i)) continue;
            if (EndOfArrayOutside(site)) continue;
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + i);
            if (map.TryGetValue(value, out ulong moved))
                BinaryUtil.WriteU64(Bytes, HeaderLength + i, moved);
        }

        MoveCompactedBounds(bounds, map, oldStart, oldEnd, newStart);

        var plainSites = NonPointerSites();
        foreach (ulong site in LivePointerSites())
        {
            if (site + 8 > DataSize) continue;
            // A field that is not a pointer can hold the same number as a dropped row's old address.
            if (plainSites.Contains(site)) continue;
            if (EndOfArrayOutside(site)) continue;
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
            if (dropped.Contains(value))
                throw new SaveFormatException($"A removed item is still referenced at {site} by {value} in {DescribeSite(site)}, so the save was not kept.");
        }
        MarkChanged();
        _ = rowLength;
    }

    private void Relocate(ulong oldStart, ulong oldEnd, ulong newStart, int rowLength) =>
        RelocateMany(new[] { (oldStart, oldEnd, newStart, rowLength) });

    private void RelocateMany((ulong OldStart, ulong OldEnd, ulong NewStart, int RowLength)[] moves)
    {
        using var _ = SaveTrace.Measure("pointer rewrite");
        var bounds = ArrayBoundSites();
        var plain = NonPointerSites();
        var overlap = OverlapSkipMask();
        var shorts = ShortTableMask();
        var known = KnownPointerSites();
        var knownMask = PointerByteMask(known);
        var sites = EnumeratePointerSites();
        // Same end-offset rule as when a CanLevelUpComponent row is dropped (multi-character level-ups).
        var levelUpEnds = LevelUpArrayEndSites();
        var moveStarts = moves.Select(m => m.OldStart).ToHashSet();
        HashSet<ulong>? sideBegins = null;
        foreach (ulong site in sites)
        {
            int i = (int)site;
            // Slot keys are packed 16-bit numbers. A key pair can equal a table
            // offset by chance, and rewriting it corrupts inventories that were
            // never edited. Array begin and end offsets are also not row pointers:
            // an end offset often equals the next table's first row. Text is not
            // a pointer either: an 8-byte window inside a name can equal a table offset.
            // Owner lists are entity indexes. An index can equal an identifier-table offset.
            // Flag bytes are shorter than a pointer and often sit off the 8-byte grid.
            if (i < 0 || i + 8 > (int)DataSize) continue;
            if (OverlapsMask(shorts, i) || plain.Contains(site)) continue;
            if (!IsTableField(site) && OverlapsMask(overlap, i)) continue;
            if (!known.Contains(site) && OverlapsMask(knownMask, i)) continue;
            ulong value = BinaryUtil.U64(Bytes, HeaderLength + i);
            bool changed = false;
            bool endOfArray = levelUpEnds.TryGetValue(site, out ulong arrayBegin);
            // Levels to 12: the end of a side-data range (a begin/end pair in a table row, such as a
            // ScriptOverrideComponent span) can equal the start of a table that was appended at the data end and moves
            // again. Treat it like a level-up array end: it only moves with its own range.
            if (!endOfArray && i >= 8 && IsTableField(site) && moveStarts.Contains(value))
            {
                ulong begin = BinaryUtil.U64(Bytes, HeaderLength + i - 8);
                sideBegins ??= SidePointerRanges().Select(range => range.Begin).ToHashSet();
                if (begin < value && value - begin <= 250000 && sideBegins.Contains(begin))
                {
                    endOfArray = true;
                    arrayBegin = begin;
                }
            }
            foreach (var move in moves)
            {
                // An end offset one past a level-up array can equal the old start of a table that grew and moved.
                // It is not a pointer into that table unless the array itself lies inside the moved range.
                // Only an end that equals the moved range's start is ambiguous; an end inside the range is left to the normal rules.
                if (endOfArray && value == move.OldStart && !(arrayBegin >= move.OldStart && arrayBegin < move.OldEnd)) continue;
                if (value < move.OldStart || value >= move.OldEnd) continue;
                if (move.RowLength > 0 && (value - move.OldStart) % (ulong)move.RowLength != 0) continue;
                if (ExactSkip(bounds, plain, site, move.OldStart, move.OldEnd, move.NewStart)) continue;
                value += move.NewStart - move.OldStart;
                changed = true;
            }
            if (changed)
                BinaryUtil.WriteU64(Bytes, HeaderLength + i, value);
        }

        foreach (var move in moves)
        {
            MoveBoundPointers(bounds, move.OldStart, move.OldEnd, move.NewStart);
            foreach (var table in Tables)
            {
                ulong start = (ulong)(table.Start - HeaderLength);
                if (start >= move.OldStart && start < move.OldEnd)
                {
                    ulong moved = start + (move.NewStart - move.OldStart);
                    table.Start = DataOffset(moved);
                    BinaryUtil.WriteU64(Bytes, table.DirectoryOffset + 40, moved);
                }
            }
        }
        foreach (var move in moves)
            RemapEntitySites(move.OldStart, move.OldEnd, move.NewStart);
        InvalidatePointerIndex();
        MarkChanged();
    }

    private static bool ExactSkip(HashSet<ulong> bounds, HashSet<ulong> plain, ulong site, ulong oldStart, ulong oldEnd, ulong newStart)
    {
        if (bounds.Contains(site) || plain.Contains(site)) return true;
        ulong length = oldEnd - oldStart;
        if (site < newStart || site >= newStart + length) return false;
        ulong original = oldStart + (site - newStart);
        return bounds.Contains(original) || plain.Contains(original);
    }

    /// <summary>
    /// Pointer fields the save structure names directly. After a pool insert
    /// these can sit off the 8-byte grid, and an aligned window that only
    /// overlaps one of them must not be rewritten.
    /// </summary>
    internal HashSet<ulong> KnownPointerSites()
    {
        if (_knownSiteCache != null && _knownSiteStamp == _layoutStamp)
            return _knownSiteCache;
        var sites = new HashSet<ulong>(LivePointerSites());
        foreach (var (begin, end) in SideRecordRanges())
        {
            for (ulong site = begin; site + 8 <= end && site + 8 <= DataSize; site += 8)
                sites.Add(site);
        }
        foreach (var (begin, end) in SidePointerRanges())
        {
            for (ulong site = begin; site + 8 <= end && site + 8 <= DataSize; site += 8)
                sites.Add(site);
        }
        foreach (ulong site in BoundPairs(ArrayBoundSites()))
        {
            sites.Add(site);
            sites.Add(site + 8);
        }
        foreach (var (site, _, length) in CollectShiftHandles(0, DataSize))
        {
            if (length > 0) sites.Add(site);
        }
        _knownSiteCache = sites;
        _knownSiteStamp = _layoutStamp;
        return sites;
    }

    internal bool[] PointerByteMask(HashSet<ulong> sites)
    {
        if (_knownMaskStamp == _layoutStamp && _knownMask.Length == (int)DataSize)
            return _knownMask;
        int size = checked((int)DataSize);
        var mask = new bool[size];
        foreach (ulong site in sites)
        {
            if (site >= (ulong)size) continue;
            int from = (int)site;
            int to = (int)Math.Min((ulong)size, site + 8);
            for (int i = from; i < to; i++)
                mask[i] = true;
        }
        if (ByName.TryGetValue("game.display_names.v2.Component", out var names))
        {
            for (int row = 0; row < names.RowCount; row++)
            {
                var data = Row(names.Name, row);
                if (data.Length < 16) continue;
                ulong begin = BinaryUtil.U64(data, 0);
                ulong end = BinaryUtil.U64(data, 8);
                if (end < begin + 32 || end - begin > 200 || end > DataSize) continue;
                var record = ReadData(begin, (int)(end - begin));
                for (int off = 0; off + 32 <= record.Length; off += 32)
                {
                    ulong ptr = BinaryUtil.U64(record, off);
                    uint len = BinaryUtil.U32(record, off + 8);
                    if (len is not (6 or 7 or 8) || ptr + len > DataSize) continue;
                    int from = (int)ptr;
                    int to = (int)(ptr + len);
                    for (int i = from; i < to; i++)
                        mask[i] = true;
                }
            }
        }
        _knownMask = mask;
        _knownMaskStamp = _layoutStamp;
        return mask;
    }

    private HashSet<ulong> ArrayBoundSites()
    {
        if (_boundSiteCache != null)
            return _boundSiteCache;
        var sites = new HashSet<ulong>();
        foreach (var table in Tables)
        {
            if (table.OwnerMapOffset < 0) continue;
            ulong mapAt = (ulong)(table.OwnerMapOffset - HeaderLength);
            sites.Add(mapAt);
            sites.Add(mapAt + 8);
        }

        AddBoundSites(sites, "game.inventory.v1.ContainerComponent", 0);
        AddBoundSites(sites, "game.inventory.v1.ContainerComponent", 16);
        AddBoundSites(sites, "game.inventory.v0.OwnerComponent", 0);
        AddBoundSites(sites, "game.v0.IsCurrentOwnerComponent", 0);
        AddBoundSites(sites, "game.v0.IsLatestOwnerComponent", 0);
        AddBoundSites(sites, "game.v0.IsOriginalOwnerComponent", 0);
        AddBoundSites(sites, "game.inventory.v0.Stack", 0);
        AddBoundSites(sites, "game.inventory.v0.Stack", 16);
        AddBoundSites(sites, "game.character_creation.v1.CharacterCreationStatsComponent", 72);
        AddBoundSites(sites, "game.approval.v0.Ratings", 16);
        AddBoundSites(sites, "game.icons.v2.Component", 0);
        // Display-name spans point into DisplayNameTS. The end of a span is the
        // start of the next row, and the last span ends where the table ends.
        AddBoundSites(sites, "game.display_names.v2.Component", 0);
        AddBoundSites(sites, "game.display_names.v2.Component", 16);
        // Shapeshift rows are a begin/end pair. The two pointers have to move together.
        AddBoundSites(sites, "game.shapeshift.v1.SharedShapeshiftComponent", 0);
        // Passive name lists are begin/end pairs. Both ends have to move together
        // when a template or icon insert shifts the strings they point at.
        AddBoundSites(sites, "game.passives.v0.ScriptPassivesComponent", 0);
        AddBoundSites(sites, "game.passives.v0.ToggledPassivesComponent", 0);
        AddBoundSites(sites, "game.passives.v0.ToggledPassivesComponent", 16);
        // Level-up selector rows hold begin/end pairs into the slot tables (and side data). The last range of a
        // table ends exactly where the table ends, so both ends have to move together.
        AddBoundSites(sites, "game.character_creation.v2.AbilityBonusSelector", 24);
        AddBoundSites(sites, "game.character_creation.v2.AbilityBonusSelector", 40);
        AddBoundSites(sites, "game.character_creation.v2.SkillSelector", 24);
        AddBoundSites(sites, "game.character_creation.v2.SpellSelector", 24);
        AddBoundSites(sites, "game.character_creation.v2.SpellSelector", 40);
        AddBoundSites(sites, "game.character_creation.v2.PassiveSelector", 24);
        AddBoundSites(sites, "game.character_creation.v2.PassiveSelector", 40);
        AddBoundSites(sites, "game.character_creation.v2.SkillExpertiseSelector", 24);
        AddBoundSites(sites, "game.character_creation.v2.AbilitySelector", 24);
        // Equipment picks (Bladesinging's weapon, a new Bard's instrument): the same begin/end pair. Without it the
        // creation copy's range broke when the table was new (Fighter 5 -> Paladin -> Bard with a lute hung at 75%).
        AddBoundSites(sites, "game.character_creation.v2.EquipmentSelector", 24);
        _boundSiteCache = sites;
        _boundSiteStamp = _layoutStamp;
        return sites;
    }

    private void RememberAddedRowSites(NewAgeTable table, int row)
    {
        ulong rowAt = (ulong)(table.Start - HeaderLength) + (ulong)(row * table.RowLength);
        if (_boundSiteCache != null)
        {
            if (table.Name is "game.inventory.v1.ContainerComponent" or "game.inventory.v0.Stack")
            {
                if (table.RowLength >= 16) _boundSiteCache.Add(rowAt);
                if (table.RowLength >= 32) _boundSiteCache.Add(rowAt + 16);
            }
            else if (table.Name is "game.inventory.v0.OwnerComponent"
                or "game.v0.IsCurrentOwnerComponent"
                or "game.v0.IsLatestOwnerComponent"
                or "game.v0.IsOriginalOwnerComponent"
                or "game.icons.v2.Component"
                or "game.display_names.v2.Component")
            {
                if (table.RowLength >= 16) _boundSiteCache.Add(rowAt);
                if (table.Name == "game.display_names.v2.Component" && table.RowLength >= 32)
                    _boundSiteCache.Add(rowAt + 16);
            }
            else if (table.Name == "game.character_creation.v1.CharacterCreationStatsComponent" && table.RowLength >= 88)
                _boundSiteCache.Add(rowAt + 72);
            else if (table.Name == "game.approval.v0.Ratings" && table.RowLength >= 32)
                _boundSiteCache.Add(rowAt + 16);
            else if (table.Name == "game.shapeshift.v1.SharedShapeshiftComponent" && table.RowLength >= 16)
            {
                _boundSiteCache.Add(rowAt);
                _boundSiteCache.Add(rowAt + 8);
            }
            else if (table.Name == "game.passives.v0.ScriptPassivesComponent" && table.RowLength >= 16)
            {
                _boundSiteCache.Add(rowAt);
                _boundSiteCache.Add(rowAt + 8);
            }
            else if (table.Name == "game.passives.v0.ToggledPassivesComponent" && table.RowLength >= 32)
            {
                _boundSiteCache.Add(rowAt);
                _boundSiteCache.Add(rowAt + 8);
                _boundSiteCache.Add(rowAt + 16);
                _boundSiteCache.Add(rowAt + 24);
            }
        }
        if (_plainSiteCache != null)
        {
            if (table.Name is "game.inventory.v0.MemberData" or "game.inventory.v0.ContainerSlotData")
            {
                if (table.RowLength >= 16) _plainSiteCache.Add(rowAt + 8);
            }
            else if (table.Name == "game.inventory.v0.StackEntry" && table.RowLength >= 8)
                _plainSiteCache.Add(rowAt);
            else if (table.Name == "game.experience.v0.ExperienceComponent")
            {
                if (table.RowLength >= 8) _plainSiteCache.Add(rowAt);
                if (table.RowLength >= 12) _plainSiteCache.Add(rowAt + 4);
            }
            else if (table.Name == "game.templates.v0.TemplateComponent" && table.RowLength >= 16)
                _plainSiteCache.Add(rowAt + 8);
            else if (table.Name == "game.visual.v5.GameObjectVisualComponent")
            {
                if (table.RowLength >= 16) _plainSiteCache.Add(rowAt + 8);
                if (table.RowLength >= 48) _plainSiteCache.Add(rowAt + 40);
            }
            else if (table.Name == "game.inventory.v1.ContainerDataComponent" && table.RowLength >= 8)
                _plainSiteCache.Add(rowAt);
            else if (table.Name == "game.shapeshift.v6.State" && table.RowLength >= 512)
            {
                foreach (int off in StatePlainOffsets)
                    if (off + 8 <= table.RowLength) _plainSiteCache.Add(rowAt + (ulong)off);
            }
            else if (table.Name == "game.hotbar.v2.Slot" && table.RowLength >= 48)
                _plainSiteCache.Add(rowAt + 40);
            else if (table.Name == "game.party.v0.RecipeData" && table.RowLength >= 24)
                _plainSiteCache.Add(rowAt + 16);
            else if (table.Name == "game.icons.v2.Component" && table.RowLength >= 16)
            {
                var data = Row(table.Name, row);
                ulong begin = BinaryUtil.U64(data, 0);
                ulong end = BinaryUtil.U64(data, 8);
                if (end >= begin + 12 && end - begin <= 200)
                    _plainSiteCache.Add(begin + 8);
            }
        }
    }

    private void AddBoundSites(HashSet<ulong> sites, string tableName, int offset)
    {
        if (!ByName.TryGetValue(tableName, out var table) || table.RowLength < offset + 16) return;
        ulong start = (ulong)(table.Start - HeaderLength);
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong rowAt = start + (ulong)(row * table.RowLength);
            sites.Add(rowAt + (ulong)offset);
            sites.Add(rowAt + (ulong)offset + 8);
        }
    }

    private void MoveBoundPointers(HashSet<ulong> bounds, ulong oldStart, ulong oldEnd, ulong newStart)
    {
        ulong delta = newStart - oldStart;
        ulong length = oldEnd - oldStart;
        foreach (ulong site in BoundPairs(bounds))
        {
            MoveBoundPair(site, oldStart, oldEnd, delta);
            if (site >= oldStart && site < oldEnd)
                MoveBoundPair(newStart + (site - oldStart), oldStart, oldEnd, delta);
        }
        _ = length;
    }

    private void MoveCompactedBounds(HashSet<ulong> bounds, Dictionary<ulong, ulong> map, ulong oldStart, ulong oldEnd, ulong newStart)
    {
        foreach (ulong site in BoundPairs(bounds))
        {
            MoveCompactedPair(site, map);
            if (newStart != oldStart && site >= oldStart && site < oldEnd)
                MoveCompactedPair(newStart + (site - oldStart), map);
        }
    }

    private void MoveCompactedPair(ulong site, Dictionary<ulong, ulong> map)
    {
        if (site + 16 > DataSize) return;
        ulong begin = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
        if (!map.TryGetValue(begin, out ulong moved)) return;
        ulong end = BinaryUtil.U64(Bytes, HeaderLength + (int)site + 8);
        BinaryUtil.WriteU64(Bytes, HeaderLength + (int)site, moved);
        BinaryUtil.WriteU64(Bytes, HeaderLength + (int)site + 8, moved + (end - begin));
    }

    private List<ulong> BoundPairs(HashSet<ulong> bounds)
    {
        var pairs = new List<ulong>();
        foreach (var (tableName, offset) in new[]
        {
            ("game.inventory.v1.ContainerComponent", 0),
            ("game.inventory.v1.ContainerComponent", 16),
            ("game.inventory.v0.OwnerComponent", 0),
            ("game.v0.IsCurrentOwnerComponent", 0),
            ("game.v0.IsLatestOwnerComponent", 0),
            ("game.v0.IsOriginalOwnerComponent", 0),
            ("game.inventory.v0.Stack", 0),
            ("game.inventory.v0.Stack", 16),
            ("game.character_creation.v1.CharacterCreationStatsComponent", 72),
            ("game.approval.v0.Ratings", 16),
            ("game.icons.v2.Component", 0),
            ("game.display_names.v2.Component", 0),
            ("game.display_names.v2.Component", 16),
            ("game.shapeshift.v1.SharedShapeshiftComponent", 0),
            ("game.passives.v0.ScriptPassivesComponent", 0),
            ("game.passives.v0.ToggledPassivesComponent", 0),
            ("game.passives.v0.ToggledPassivesComponent", 16)
        })
        {
            if (!ByName.TryGetValue(tableName, out var table) || table.RowLength < offset + 16) continue;
            ulong start = (ulong)(table.Start - HeaderLength);
            for (int row = 0; row < table.RowCount; row++)
                pairs.Add(start + (ulong)(row * table.RowLength + offset));
        }
        _ = bounds;
        return pairs;
    }

    private void MoveBoundPair(ulong site, ulong oldStart, ulong oldEnd, ulong delta)
    {
        if (site + 16 > DataSize) return;
        ulong begin = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
        if (begin < oldStart || begin >= oldEnd) return;
        ulong end = BinaryUtil.U64(Bytes, HeaderLength + (int)site + 8);
        BinaryUtil.WriteU64(Bytes, HeaderLength + (int)site, begin + delta);
        BinaryUtil.WriteU64(Bytes, HeaderLength + (int)site + 8, end + delta);
    }

    /// <summary>
    /// Length-prefixed text stored after the owner map. These bytes are not pointers,
    /// even when an 8-byte window inside them equals a table offset.
    /// </summary>
    internal List<(ulong Begin, ulong End)> TextRanges()
    {
        if (_textRangeCache != null && _textRangeStamp == _layoutStamp)
            return _textRangeCache;
        var ranges = new List<(ulong Begin, ulong End)>();
        var level = Require("core.v0.Level");
        ulong sideStart = BinaryUtil.U64(Bytes, level.Start + 24);
        var structured = StructuredMask();
        void Scan(ReadOnlySpan<byte> data)
        {
            for (int off = 0; off + 12 <= data.Length; off += 8)
            {
                ulong ptr = BinaryUtil.U64(data, off);
                uint len = BinaryUtil.U32(data, off + 8);
                if (len == 0 || len > 512 || ptr < sideStart || ptr > DataSize || len > DataSize - ptr) continue;
                if (!LooksLikeText(ptr, len)) continue;
                // Tables can be appended after the owner map while a batch is
                // open. A pointer field whose bytes happen to be printable is
                // not a string, and treating it as one freezes that pointer.
                if (MaskOverlaps(structured, ptr, ptr + len)) continue;
                ranges.Add((ptr, ptr + len));
            }
        }

        foreach (var table in Tables)
        {
            if (table.Name == "core.v0.EntityId") continue;
            for (int row = 0; row < table.RowCount; row++)
                Scan(Row(table.Name, row));
        }
        // Script and toggled passive names are 16-byte views. The view length
        // does not include the trailing NUL, and a later template insert can
        // leave those strings off the 8-byte grid. An 8-byte window that
        // overlaps the name must not be rewritten as a pointer.
        AddPassiveNameRanges(ranges, "game.passives.v0.ScriptPassivesComponent", 0);
        AddPassiveNameRanges(ranges, "game.passives.v0.ToggledPassivesComponent", 0);

        for (int pass = 0; pass < 4; pass++)
        {
            int before = ranges.Count;
            for (int r = 0; r < before; r++)
            {
                var range = ranges[r];
                if (range.End <= range.Begin || range.End - range.Begin > 4096) continue;
                Scan(ReadData(range.Begin, (int)(range.End - range.Begin)));
            }
            if (ranges.Count == before) break;
        }
        _textRangeCache = ranges;
        _textRangeStamp = _layoutStamp;
        return ranges;
    }

    private void AddPassiveNameRanges(List<(ulong Begin, ulong End)> ranges, string tableName, int offset)
    {
        if (!ByName.TryGetValue(tableName, out var table) || table.RowLength < offset + 16) return;
        for (int row = 0; row < table.RowCount; row++)
        {
            var data = Row(tableName, row);
            ulong begin = BinaryUtil.U64(data, offset);
            ulong end = BinaryUtil.U64(data, offset + 8);
            if (begin == ulong.MaxValue || end <= begin || end > DataSize || (end - begin) % 16 != 0) continue;
            for (ulong at = begin; at + 16 <= end; at += 16)
            {
                var view = ReadData(at, 16);
                ulong pointer = BinaryUtil.U64(view, 0);
                uint length = BinaryUtil.U32(view, 8);
                if (length == 0 || length > 120 || pointer > DataSize || length > DataSize - pointer) continue;
                if (!LooksLikeText(pointer, length)) continue;
                var level = Require("core.v0.Level");
                ulong sideStart = BinaryUtil.U64(Bytes, level.Start + 24);
                if (pointer < sideStart) continue;
                ulong textEnd = pointer + length;
                if (textEnd < DataSize && Bytes[HeaderLength + (int)textEnd] == 0)
                    textEnd++;
                ranges.Add((pointer, textEnd));
            }
        }
    }

    private bool[] TextMask()
    {
        using var _ = SaveTrace.Measure("text mask");
        // v1.0.3: strings that only side arrays point at are text too. The
        // side-range walk follows those string pointers as if they were
        // records, so an 8-byte window over the end of a name (for example
        // "elm" from "Interrupt_Overwhelm" plus its zero padding, 0x6D6C65)
        // was taken as a pointer once the working data grew past that number,
        // and a pool insert or table move rewrote the name's bytes.
        var side = SideTextRanges();
        var payload = PayloadRanges();
        if (side.Count == 0 && payload.Count == 0)
            return FillMask(ref _textMask, TextRanges());
        var all = new List<(ulong Begin, ulong End)>(TextRanges());
        all.AddRange(side);
        // v1.2.0: portrait images are byte payloads; a window inside one is never a pointer.
        all.AddRange(payload);
        return FillMask(ref _textMask, all);
    }

    /// <summary>
    /// v1.0.3: strings named by a text pointer (a pointer followed by a length)
    /// inside the side arrays and records, such as the interrupt preference
    /// names. Only plain text counts: printable bytes, with zero bytes allowed
    /// only at the end, so a pointer value is never taken for a name.
    /// </summary>
    internal List<(ulong Begin, ulong End)> SideTextRanges()
    {
        if (_sideTextCache != null && _sideTextStamp == _layoutStamp)
            return _sideTextCache;
        var ranges = new List<(ulong Begin, ulong End)>();
        var level = Require("core.v0.Level");
        ulong sideStart = BinaryUtil.U64(Bytes, level.Start + 24);
        ulong size = DataSize;
        bool[]? structured = null;
        foreach (var (begin, end) in SidePointerRanges())
        {
            if (end <= begin || end > size) continue;
            for (ulong site = begin; site + 12 <= end; site += 8)
            {
                ulong ptr = BinaryUtil.U64(Bytes, HeaderLength + (int)site);
                uint len = BinaryUtil.U32(Bytes, HeaderLength + (int)site + 8);
                if (len == 0 || len > 512 || ptr < sideStart || ptr > size || len > size - ptr) continue;
                if (!IsPlainText(ptr, len)) continue;
                structured ??= StructuredMask();
                if (MaskOverlaps(structured, ptr, ptr + len)) continue;
                ranges.Add((ptr, ptr + len));
            }
        }
        _sideTextCache = ranges;
        _sideTextStamp = _layoutStamp;
        return ranges;
    }

    private bool IsPlainText(ulong ptr, uint len)
    {
        if (ptr > DataSize || len > DataSize - ptr) return false;
        int visible = 0;
        bool ended = false;
        for (int i = 0; i < (int)len; i++)
        {
            byte b = Bytes[HeaderLength + (int)ptr + i];
            if (b == 0) { ended = true; continue; }
            if (ended || b < 32 || b > 126) return false;
            visible++;
        }
        return visible >= 2;
    }

    internal bool[] ShortTableMask()
    {
        int size = checked((int)DataSize);
        if (_shortStamp == _layoutStamp && _shortMask.Length == size)
            return _shortMask;
        if (_shortMask.Length != size) _shortMask = new bool[size];
        else Array.Clear(_shortMask);
        foreach (var table in Tables)
        {
            if (table.RowLength >= 8) continue;
            ulong start = (ulong)(table.Start - HeaderLength);
            ulong end = start + (ulong)(table.RowCount * table.RowLength);
            if (end <= start || start >= (ulong)size) continue;
            int from = (int)start;
            int to = (int)Math.Min(end, (ulong)size);
            for (int i = from; i < to; i++)
                _shortMask[i] = true;
        }
        _shortStamp = _layoutStamp;
        return _shortMask;
    }

    private bool[] OverlapSkipMask()
    {
        if (_overlapStamp == _layoutStamp && _overlapMask.Length == (int)DataSize)
            return _overlapMask;
        var keys = FillMask(ref _keyMask, ContainerKeyRanges());
        var owners = FillMask(ref _ownerMask, OwnerArrayRanges());
        var text = TextMask();
        int size = keys.Length;
        if (_overlapMask.Length != size) _overlapMask = new bool[size];
        for (int i = 0; i < size; i++)
            _overlapMask[i] = keys[i] || owners[i] || text[i];
        _overlapStamp = _layoutStamp;
        return _overlapMask;
    }

    private bool[] ExactSkipMask(HashSet<ulong> bounds, HashSet<ulong> plain, ulong oldStart, ulong oldEnd, ulong newStart)
    {
        int size = checked((int)DataSize);
        if (_exactMask.Length != size) _exactMask = new bool[size];
        else Array.Clear(_exactMask);
        MarkExact(_exactMask, bounds, oldStart, oldEnd, newStart);
        MarkExact(_exactMask, plain, oldStart, oldEnd, newStart);
        return _exactMask;
    }

    private static void MarkExact(bool[] mask, HashSet<ulong> sites, ulong oldStart, ulong oldEnd, ulong newStart)
    {
        ulong length = oldEnd - oldStart;
        foreach (ulong site in sites)
        {
            if (site < (ulong)mask.Length) mask[site] = true;
            if (site < oldStart || site >= oldEnd) continue;
            ulong moved = newStart + (site - oldStart);
            if (moved < (ulong)mask.Length) mask[moved] = true;
        }
        _ = length;
    }

    private bool[] FillMask(ref bool[] buffer, List<(ulong Begin, ulong End)> ranges)
    {
        int size = checked((int)DataSize);
        if (buffer.Length != size) buffer = new bool[size];
        else Array.Clear(buffer);
        foreach (var (begin, end) in ranges)
        {
            if (end <= begin || begin >= (ulong)size) continue;
            int from = (int)begin;
            int to = (int)Math.Min(end, (ulong)size);
            for (int i = from; i < to; i++)
                buffer[i] = true;
        }
        return buffer;
    }

    private static bool OverlapsMask(bool[] mask, int site)
    {
        int end = site + 8;
        if (end > mask.Length) end = mask.Length;
        for (int i = site; i < end; i++)
        {
            if (mask[i]) return true;
        }
        return false;
    }

    private bool[] StructuredMask()
    {
        int size = checked((int)DataSize);
        var mask = new bool[size];
        MarkMask(mask, TableRanges());
        MarkMask(mask, OwnerArrayRanges());
        ulong mapStart = BinaryUtil.U64(Bytes, Require("core.v0.Level").Start + 16);
        ulong mapEnd = BinaryUtil.U64(Bytes, Require("core.v0.Level").Start + 24);
        MarkMask(mask, mapStart, mapEnd);
        return mask;
    }

    private bool LooksLikeText(ulong ptr, uint len)
    {
        if (ptr > DataSize || len > DataSize - ptr) return false;
        bool visible = false;
        for (int i = 0; i < (int)len; i++)
        {
            byte b = Bytes[HeaderLength + (int)ptr + i];
            if (b != 0 && (b < 32 || b > 126)) return false;
            if (b >= 32 && b <= 126) visible = true;
        }
        return visible;
    }

    /// <summary>
    /// Inventory slot numbers and slot positions sit in the second half of a
    /// 16-byte record. A slot of 40 is also the first identifier-table row, so
    /// treating that field as a pointer rewrites the slot when the table moves.
    /// </summary>
    internal HashSet<ulong> NonPointerSites()
    {
        if (_plainSiteCache != null)
            return _plainSiteCache;
        var sites = new HashSet<ulong>();
        AddFieldSites(sites, "game.inventory.v0.MemberData", 8);
        AddFieldSites(sites, "game.inventory.v0.ContainerSlotData", 8);
        AddFieldSites(sites, "game.inventory.v0.StackEntry", 0);
        // These fields are counts, lengths, or experience. A value such as 40 or
        // 7688 can equal a table offset, and rewriting it corrupts the save.
        AddFieldSites(sites, "game.experience.v0.ExperienceComponent", 0);
        AddFieldSites(sites, "game.experience.v0.ExperienceComponent", 4);
        AddFieldSites(sites, "game.templates.v0.TemplateComponent", 8);
        AddFieldSites(sites, "game.visual.v5.GameObjectVisualComponent", 8);
        AddFieldSites(sites, "game.visual.v5.GameObjectVisualComponent", 40);
        AddFieldSites(sites, "game.inventory.v1.ContainerDataComponent", 0);
        AddIconRecordLengths(sites);
        // v1.2.0: the field at +504 of a shapeshift State row is not a pointer. In game-written
        // saves it holds 0, small numbers, values past the end of the data, or runtime-looking
        // values. When it happened to equal the old address of a moved Wielding row, the rewrite
        // replaced it (Wyll campaign, Wilderness - 1h 17m), and the dropped-row check could refuse
        // the save with "A removed item is still referenced ... in game.shapeshift.v6.State".
        AddFieldSites(sites, "game.shapeshift.v6.State", 504);
        // v1.2.0: the shapeshift enum tables (game.shapeshift.v0.EAbility, EArmorType, EBodyType,
        // ECharacterFootStepsType, EIdentityState, ...) hold enum values, packed 16-bit values and
        // runtime leftovers, not file pointers. Game-written saves hold values past the end of the
        // data there. When such a value happened to equal an address the packer moves, it was
        // rewritten (Wyll campaign, Wilderness - 1h 17m: EAbility rows 1, 3 and 4).
        foreach (var table in Tables)
        {
            if (!table.Name.StartsWith("game.shapeshift.v0.E", StringComparison.Ordinal) || table.RowLength < 8) continue;
            ulong start = (ulong)(table.Start - HeaderLength);
            for (int row = 0; row < table.RowCount; row++)
                for (int off = 0; off + 8 <= table.RowLength; off += 8)
                    sites.Add(start + (ulong)(row * table.RowLength + off));
        }
        // v1.2.0: game.hotbar.v2.Slot +40 holds a one-byte flag (0 or 1 in every game-written save
        // checked) followed by padding that often holds leftovers. The 8-byte window is not a pointer.
        // It was rewritten during repeat edits (Tav Blighted Village, Wyll Wilderness, Last Light).
        AddFieldSites(sites, "game.hotbar.v2.Slot", 40);
        // v1.2.0: game.party.v0.RecipeData +16 is a flag (byte 0 is 0 or 1 on every recipe in the
        // test saves) followed by leftovers. v1.0.3 rewrote it (Tav Blighted Village, recipe row 0).
        AddFieldSites(sites, "game.party.v0.RecipeData", 16);
        // v1.2.0: shapeshift State fields that hold values past the end of the data in game-written
        // saves (so they are never file pointers): small enums, packed 16-bit values and leftovers.
        // Inside-the-data values in these fields (2, 0x195, 0x30, ...) were rewritten by v1.0.3
        // (+88, +96, +160, +200, +312 Last Light; +320, +416 Rosymorn; +504 Wyll and Last Light).
        // The real pointer fields of a State row hold only zero or valid addresses.
        foreach (int off in StatePlainOffsets)
            AddFieldSites(sites, "game.shapeshift.v6.State", off);
        // v1.2.0: every field whose value was past the end of the data when the save was read.
        foreach (var table in Tables)
        {
            if (table.LoadPlain == null) continue;
            ulong start = (ulong)(table.Start - HeaderLength);
            int rows = Math.Min(table.RowCount, table.LoadPlain.Count);
            for (int row = 0; row < rows; row++)
            {
                var offs = table.LoadPlain[row];
                if (offs == null) continue;
                foreach (var (off, value) in offs)
                {
                    // A field the editor has since written (a new pointer or value) is no longer
                    // the plain number the game wrote, so it is handled like any other field.
                    ulong site = start + (ulong)(row * table.RowLength + off);
                    if (BinaryUtil.U64(Bytes, HeaderLength + (int)site) == value)
                        sites.Add(site);
                }
            }
        }
        _plainSiteCache = sites;
        _plainSiteStamp = _layoutStamp;
        return sites;
    }

    /// <summary>
    /// game.shapeshift.v6.State offsets that held values past the end of the data in at least one
    /// game-written test save (Wyll, Tav x2, Last Light, Rosymorn, Honour). Offsets 24, 32, 48, 56, 64,
    /// 72, 128, 152, 168, 176, 208-232, 256, 272-296, 344-368, 400, 424-440, 456 and 512+ (except the
    /// ones below) only ever held zero or valid addresses and stay pointer fields.
    /// </summary>
    internal static readonly int[] StatePlainOffsets =
    {
        0, 8, 16, 40, 80, 88, 96, 104, 112, 120, 136, 144, 160, 200, 264, 304, 312, 320, 336, 376,
        408, 416, 448, 464, 504, 544, 568, 592, 640,
    };

    /// <summary>
    /// v1.2.0: byte payloads that are not text and not pointers: custom character-creation portraits
    /// (WebP images named by game.icon.v0.CharacterCreationCustomIconComponent +0/+8). An 8-byte window
    /// over the end of an image was rewritten as a pointer (Rosymorn, Wyll's portrait, last 4 bytes).
    /// </summary>
    internal List<(ulong Begin, ulong End)> PayloadRanges()
    {
        var ranges = new List<(ulong Begin, ulong End)>();
        // v1.2.0: visual records (pointer +32, byte length +40) are payloads too.
        foreach (var (ptr, end, _) in VisualRecords())
            ranges.Add((ptr, end));
        // v1.2.0: dialog rate-limit history entries are 32 bytes each (a dialog GUID, a number and
        // flags) with no pointers. A GUID window past the end of the data at load was rewritten as
        // a pointer once the working block grew (Rosymorn, 3 bytes at +21581).
        if (ByName.TryGetValue("game.dialog.v0.ADRateLimitingHistoryComponent", out var history) && history.RowLength >= 16)
        {
            for (int row = 0; row < history.RowCount; row++)
            {
                ulong begin = ReadU64(history.Name, row, 0);
                ulong end = ReadU64(history.Name, row, 8);
                if (begin == ulong.MaxValue || end <= begin || end > DataSize || (end - begin) % 32 != 0) continue;
                ranges.Add((begin, end));
            }
        }
        if (!ByName.TryGetValue("game.icon.v0.CharacterCreationCustomIconComponent", out var icons) || icons.RowLength < 16)
            return ranges;
        for (int row = 0; row < icons.RowCount; row++)
        {
            ulong begin = ReadU64(icons.Name, row, 0);
            ulong end = ReadU64(icons.Name, row, 8);
            if (begin == ulong.MaxValue || end <= begin || end > DataSize) continue;
            ranges.Add((begin, end));
        }
        return ranges;
    }

    /// <summary>
    /// v1.2.0: records named by game.visual.v5.GameObjectVisualComponent +32 (pointer) and +40 (byte
    /// length), in the side data after the owner map. Returns begin, end and the pointer's site.
    /// </summary>
    internal List<(ulong Begin, ulong End, ulong Site)> VisualRecords()
    {
        var list = new List<(ulong Begin, ulong End, ulong Site)>();
        if (!ByName.TryGetValue("game.visual.v5.GameObjectVisualComponent", out var table) || table.RowLength < 48)
            return list;
        var level = Require("core.v0.Level");
        ulong sideStart = BinaryUtil.U64(Bytes, level.Start + 24);
        ulong start = (ulong)(table.Start - HeaderLength);
        for (int row = 0; row < table.RowCount; row++)
        {
            var data = Row(table.Name, row);
            ulong ptr = BinaryUtil.U64(data, 32);
            uint len = BinaryUtil.U32(data, 40);
            if (len == 0 || len > 4096 || ptr == ulong.MaxValue || ptr < sideStart || ptr > DataSize || len > DataSize - ptr) continue;
            list.Add((ptr, ptr + len, start + (ulong)(row * table.RowLength + 32)));
        }
        if (list.Count == 0) return list;
        // v1.2.0: a record that overlaps table rows, an owner map or another table's array is not a
        // separate record. Game-written saves never do this; a save from an older editor that
        // retargeted the pointer onto other data does, and that data must stay checked, not masked.
        var occupied = OccupiedRanges(sideStart, table.Name);
        list.RemoveAll(record => OverlapsAny(occupied, record.Begin, record.End));
        return list;
    }

    private List<(ulong Begin, ulong End)> OccupiedRanges(ulong sideStart, string except)
    {
        var level = Require("core.v0.Level");
        var ranges = new List<(ulong Begin, ulong End)>
        {
            (BinaryUtil.U64(Bytes, level.Start + 16), BinaryUtil.U64(Bytes, level.Start + 24)),
        };
        foreach (var t in Tables)
        {
            ulong tStart = (ulong)(t.Start - HeaderLength);
            ranges.Add((tStart, tStart + (ulong)(t.RowCount * t.RowLength)));
            if (t.Owners != null && t.OwnerMapOffset >= 0)
            {
                ulong ob = BinaryUtil.U64(Bytes, t.OwnerMapOffset);
                ulong oe = BinaryUtil.U64(Bytes, t.OwnerMapOffset + 8);
                if (ob != ulong.MaxValue && oe > ob) ranges.Add((ob, oe));
            }
            if (t.Name == except || t.Name is "core.v0.EntityId" or "core.v0.Level" || t.RowLength < 16) continue;
            for (int row = 0; row < t.RowCount; row++)
            {
                int at = t.Start + row * t.RowLength;
                for (int off = 0; off + 16 <= t.RowLength; off += 16)
                {
                    ulong b = BinaryUtil.U64(Bytes, at + off);
                    ulong e = BinaryUtil.U64(Bytes, at + off + 8);
                    if (b == ulong.MaxValue || e <= b || b < sideStart || e > DataSize || e - b > 250000) continue;
                    ranges.Add((b, e));
                }
            }
        }
        ranges.Sort((x, y) => x.Begin.CompareTo(y.Begin));
        var merged = new List<(ulong Begin, ulong End)>();
        foreach (var r in ranges)
        {
            if (r.End <= r.Begin) continue;
            if (merged.Count > 0 && r.Begin <= merged[^1].End)
                merged[^1] = (merged[^1].Begin, Math.Max(merged[^1].End, r.End));
            else merged.Add(r);
        }
        return merged;
    }

    private static bool OverlapsAny(List<(ulong Begin, ulong End)> merged, ulong begin, ulong end)
    {
        // merged: sorted, non-overlapping. Find the last range starting before end.
        int lo = 0, hi = merged.Count;
        while (lo < hi) { int mid = (lo + hi) / 2; if (merged[mid].Begin < end) lo = mid + 1; else hi = mid; }
        return lo > 0 && merged[lo - 1].End > begin;
    }

    private void AddIconRecordLengths(HashSet<ulong> sites)
    {
        if (!ByName.TryGetValue("game.icons.v2.Component", out var table)) return;
        for (int row = 0; row < table.RowCount; row++)
        {
            var data = Row(table.Name, row);
            if (data.Length < 16) continue;
            ulong begin = BinaryUtil.U64(data, 0);
            ulong end = BinaryUtil.U64(data, 8);
            if (end < begin + 12 || end - begin > 200) continue;
            sites.Add(begin + 8);
        }
    }

    private void AddFieldSites(HashSet<ulong> sites, string tableName, int offset)
    {
        if (!ByName.TryGetValue(tableName, out var table) || table.RowLength < offset + 8) return;
        ulong start = (ulong)(table.Start - HeaderLength);
        for (int row = 0; row < table.RowCount; row++)
            sites.Add(start + (ulong)(row * table.RowLength + offset));
    }

    /// <summary>
    /// Adds an empty owned component table when a verified item needs a table
    /// this save does not yet have. The new table takes a free owner-map slot.
    /// </summary>
    public void EnsureOwnedTable(string name, int rowLength)
    {
        if (ByName.TryGetValue(name, out var existing))
        {
            if (existing.RowLength != rowLength)
                throw new SaveFormatException($"The '{name}' table has a different row size than the verified item.");
            return;
        }
        if (rowLength <= 0)
            throw new SaveFormatException($"The '{name}' table has no verified row size.");
        if (!ItemShapeData.TryTableHash(name, out ulong hash))
            throw new SaveFormatException($"This save has no '{name}' table, and the editor has no verified table record for it.");

        FlushDeferredRelocate();
        var level = Require("core.v0.Level");
        ulong mapStart = BinaryUtil.U64(Bytes, level.Start + 16);
        ulong mapEnd = BinaryUtil.U64(Bytes, level.Start + 24);
        int mapAt = DataOffset(mapStart);
        int slots = checked((int)((mapEnd - mapStart) / 32));
        int freeAt = -1;
        for (int slot = 0; slot < slots; slot++)
        {
            int at = mapAt + slot * 32;
            if (BinaryUtil.U64(Bytes, at) == ulong.MaxValue)
            {
                freeAt = at;
                break;
            }
        }
        if (freeAt < 0)
            throw new SaveFormatException($"This save has no free owner-map slot for '{name}'.");

        byte[] nameBytes = System.Text.Encoding.UTF8.GetBytes(name);
        int dataSize = (int)DataSize;
        int nameSize = (int)BinaryUtil.U32(Bytes, 32);
        int tableCount = BinaryUtil.U16(Bytes, 36);
        int namesAt = HeaderLength + dataSize;
        int recordsAt = namesAt + nameSize;
        int recordBytes = tableCount * 48;
        int added = nameBytes.Length + 48;
        EnsureBlobCapacity(BlobLength + added);
        var records = Bytes.AsSpan(recordsAt, recordBytes).ToArray();
        nameBytes.CopyTo(Bytes.AsSpan(recordsAt));
        records.CopyTo(Bytes.AsSpan(recordsAt + nameBytes.Length));
        int recordAt = recordsAt + nameBytes.Length + recordBytes;
        Bytes.AsSpan(recordAt, 48).Clear();
        BinaryUtil.WriteU64(Bytes, recordAt, (ulong)nameSize);
        BinaryUtil.WriteU32(Bytes, recordAt + 8, (uint)nameBytes.Length);
        uint sampleUnk = tableCount > 0 ? BinaryUtil.U32(Bytes, recordsAt + nameBytes.Length + 12) : 0;
        BinaryUtil.WriteU32(Bytes, recordAt + 12, sampleUnk);
        BinaryUtil.WriteU64(Bytes, recordAt + 16, hash);
        BinaryUtil.WriteU32(Bytes, recordAt + 24, (uint)rowLength);
        BinaryUtil.WriteU64(Bytes, recordAt + 32, 0);
        BinaryUtil.WriteU64(Bytes, recordAt + 40, 0);

        BlobLength += added;
        BinaryUtil.WriteU32(Bytes, 32, (uint)(nameSize + nameBytes.Length));
        BinaryUtil.WriteU64(Bytes, 24, BinaryUtil.U64(Bytes, 24) + (ulong)added);
        BinaryUtil.WriteU16(Bytes, 36, (ushort)(tableCount + 1));

        ulong empty = DataSize;
        BinaryUtil.WriteU64(Bytes, freeAt, empty);
        BinaryUtil.WriteU64(Bytes, freeAt + 8, empty);
        BinaryUtil.WriteU64(Bytes, freeAt + 16, (ulong)tableCount);
        BinaryUtil.WriteU64(Bytes, freeAt + 24, 0);

        var table = new NewAgeTable
        {
            Name = name,
            RowLength = rowLength,
            RowCount = 0,
            Start = HeaderLength,
            Index = tableCount,
            DirectoryOffset = recordAt,
            Capacity = 0,
            OwnerMapOffset = freeAt,
            Owners = Array.Empty<int>(),
            OwnerCapacity = 0
        };
        Tables.Add(table);
        ByName[name] = table;
        ShiftDirectory(0);
        MarkChanged();
    }

    private void ShiftDirectory(int added)
    {
        // Directory records sit after the data. Growing the data moves them, so
        // remember the new record positions.
        int dataSize = (int)DataSize;
        int nameSize = (int)BinaryUtil.U32(Bytes, 32);
        int recordsAt = HeaderLength + dataSize + nameSize;
        for (int i = 0; i < Tables.Count; i++)
            Tables[i].DirectoryOffset = recordsAt + i * 48;
        _ = added;
    }
}
