namespace Bg3Editor.Core;

public sealed partial class NewAgeBlob
{
    /// <summary>
    /// Rewrites the character block into the layout the game itself writes:
    /// the identifier table at the front, tables in directory order, owner
    /// arrays packed in front of the owner map, and side data after that map.
    /// Bytes left behind by an earlier copy are dropped.
    /// </summary>
    public void PackToGameLayout()
    {
        PackWorkingLayout();
        VerifyGameLayout();
        VerifyPackedHeapPointers();
    }

    /// <summary>
    /// Drops leftover table copies and restores the game layout without the
    /// final structural check. A batch uses this to keep memory flat, then
    /// checks the layout once after the last item.
    /// </summary>
    public void PackWorkingLayout()
    {
        FlushDeferredRelocate();
        byte[] packed = NewAgePacker.Pack(this);
        var loadPlain = SnapshotLoadPlain();
        Bytes = packed;
        BlobLength = packed.Length;
        MarkChanged();
        Tables.Clear();
        ByName.Clear();
        Entities.Clear();
        EntityIndex.Clear();
        Parse();
        // Packing keeps every row in order, so the fields recorded when the save was read stay valid.
        CaptureLoadPlain();
        RestoreLoadPlain(loadPlain);
    }

    /// <summary>
    /// Checks the offsets, order, sizes, and alignment the game uses in its own saves.
    /// </summary>
    public void VerifyGameLayout()
    {
        var level = Require("core.v0.Level");
        var ids = Require("core.v0.EntityId");
        if (level.Start - HeaderLength != 8)
            throw new SaveFormatException("The character level table is not at the start of the character block, so the save was not kept.");
        if (ids.Start - HeaderLength != 40)
            throw new SaveFormatException("The identifier table is not directly after the level table, so the save was not kept.");
        VerifyEntityLayout();

        var ordered = Tables.OrderBy(table => table.Index).ToList();
        ulong cursor = 8;
        foreach (var table in ordered)
        {
            int align = AlignmentOf(table.RowLength);
            ulong expect = AlignUp(cursor, align);
            ulong start = (ulong)(table.Start - HeaderLength);
            if (start != expect)
                throw new SaveFormatException($"The '{table.Name}' table is not packed in the game's order, so the save was not kept.");
            cursor = start + (ulong)(table.RowCount * table.RowLength);
        }

        foreach (var table in ordered)
        {
            if (table.Owners == null || table.OwnerMapOffset < 0) continue;
            ulong begin = BinaryUtil.U64(Bytes, table.OwnerMapOffset);
            ulong end = BinaryUtil.U64(Bytes, table.OwnerMapOffset + 8);
            if (begin != cursor || end != begin + (ulong)table.Owners.Length * 4)
                throw new SaveFormatException($"The owner list for '{table.Name}' is not packed in the game's order, so the save was not kept.");
            cursor = end;
        }

        ulong mapStart = BinaryUtil.U64(Bytes, level.Start + 16);
        ulong mapEnd = BinaryUtil.U64(Bytes, level.Start + 24);
        if (mapStart != AlignUp(cursor, 8) || mapEnd < mapStart || (mapEnd - mapStart) % 32 != 0)
            throw new SaveFormatException("The owner map is not packed after the owner lists, so the save was not kept.");
        if (mapEnd > DataSize)
            throw new SaveFormatException("The owner map runs past the character data, so the save was not kept.");

        foreach (var table in ordered)
        {
            ulong start = (ulong)(table.Start - HeaderLength);
            ulong end = start + (ulong)(table.RowCount * table.RowLength);
            if (end > mapStart)
                throw new SaveFormatException($"The '{table.Name}' table overlaps the owner map, so the save was not kept.");
        }

        VerifyRecordsInTable("game.icons.v2.Component", "game.icons.v1.Icon", "icon");
        VerifyRecordsInTable("game.display_names.v2.Component", "game.display_names.v0.DisplayNameTS", "display name");
        VerifyPointersAtRows(SenseComponent, AwarenessTable, "sense");
        VerifyOwnerLists();
        NewAgePacker.VerifyNoOrphanData(this, mapEnd);
    }

    /// <summary>
    /// Each inventory owner list is a side array of identifier pointers. Those
    /// pointers have to keep naming the same inventories after the identifier
    /// table grows.
    /// </summary>
    public void VerifyOwnerLists()
    {
        if (!ByName.TryGetValue("game.inventory.v0.OwnerComponent", out var table) || table.Owners == null) return;
        var containers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ByName.TryGetValue("game.inventory.v1.ContainerComponent", out var containerTable) && containerTable.Owners != null)
        {
            for (int row = 0; row < containerTable.RowCount; row++)
                containers.Add(Entities[containerTable.Owners[row]].ToText());
        }

        for (int row = 0; row < table.RowCount; row++)
        {
            string main = ReadIdentifier(ReadU64(table.Name, row, 16));
            if (!EntityIndex.ContainsKey(main) || !containers.Contains(main))
                throw new SaveFormatException("An inventory owner does not name its pack, so the save was not kept.");

            ulong begin = ReadU64(table.Name, row, 0);
            ulong end = ReadU64(table.Name, row, 8);
            if (begin == ulong.MaxValue && end == ulong.MaxValue)
                throw new SaveFormatException("An inventory owner list is damaged, so the save was not kept.");
            if (end < begin || end > DataSize || (end - begin) % 8 != 0)
                throw new SaveFormatException("An inventory owner list is damaged, so the save was not kept.");

            bool sawMain = false;
            for (ulong at = begin; at + 8 <= end; at += 8)
            {
                string inventory = ReadIdentifier(BinaryUtil.U64(Bytes, HeaderLength + (int)at));
                if (!EntityIndex.ContainsKey(inventory) || !containers.Contains(inventory))
                    throw new SaveFormatException("An inventory owner list names something that is not a pack, so the save was not kept.");
                if (inventory.Equals(main, StringComparison.OrdinalIgnoreCase)) sawMain = true;
            }
            if (!sawMain)
                throw new SaveFormatException("An inventory owner list no longer names its pack, so the save was not kept.");
        }
    }

    private string ReadIdentifier(ulong pointer)
    {
        var ids = Require("core.v0.EntityId");
        ulong idStart = (ulong)(ids.Start - HeaderLength);
        ulong idEnd = idStart + (ulong)ids.RowCount * 16;
        if (pointer < idStart || pointer + 16 > idEnd || (pointer - idStart) % 16 != 0)
            throw new SaveFormatException("An inventory reference points outside the identifier table, so the save was not kept.");
        return new LarianGuid(ReadData(pointer, 16).ToArray()).ToText();
    }

    /// <summary>
    /// Resolved inventory identifiers named by each owner list. Used to confirm
    /// that adding an item did not retarget an existing owner.
    /// </summary>
    public Dictionary<string, string> OwnerListKeys()
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!ByName.TryGetValue("game.inventory.v0.OwnerComponent", out var table) || table.Owners == null)
            return keys;
        for (int row = 0; row < table.RowCount; row++)
        {
            string owner = Entities[table.Owners[row]].ToText();
            ulong begin = ReadU64(table.Name, row, 0);
            ulong end = ReadU64(table.Name, row, 8);
            var parts = new List<string> { ReadIdentifier(ReadU64(table.Name, row, 16)) };
            if (begin != ulong.MaxValue && end > begin && end <= DataSize)
            {
                for (ulong at = begin; at + 8 <= end; at += 8)
                    parts.Add(ReadIdentifier(BinaryUtil.U64(Bytes, HeaderLength + (int)at)));
            }
            keys[owner] = string.Join(",", parts);
        }
        return keys;
    }

    private void VerifyRecordsInTable(string componentName, string tableName, string label)
    {
        if (!ByName.TryGetValue(componentName, out var component) || component.RowCount == 0) return;
        if (!ByName.TryGetValue(tableName, out var table) || table.RowLength == 0) return;
        ulong start = (ulong)(table.Start - HeaderLength);
        ulong stop = start + (ulong)(table.RowCount * table.RowLength);
        for (int row = 0; row < component.RowCount; row++)
        {
            ulong begin = ReadU64(componentName, row, 0);
            ulong end = ReadU64(componentName, row, 8);
            if (end <= begin || end > DataSize)
                throw new SaveFormatException($"A {label} record is outside the character data, so the save was not kept.");
            if (begin < start || end > stop || (begin - start) % (ulong)table.RowLength != 0 || (end - begin) % (ulong)table.RowLength != 0)
                throw new SaveFormatException($"A {label} record sits outside the save's {label} table, so the save was not kept.");
        }
    }

    internal const string SenseComponent = "game.capabilities.v0.CanSenseComponent";
    internal const string AwarenessTable = "game.capabilities.v0.EAwarenessCapabilities";

    /// <summary>
    /// v1.0.3: the row of the save's shared awareness table that holds
    /// <paramref name="value"/>. The game points every sense row at one of
    /// these shared rows.
    /// </summary>
    internal bool TryAwarenessRow(ulong value, out ulong at)
    {
        at = 0;
        if (!ByName.TryGetValue(AwarenessTable, out var table) || table.RowLength != 8) return false;
        for (int row = 0; row < table.RowCount; row++)
        {
            if (ReadU64(table.Name, row, 0) != value) continue;
            at = (ulong)(table.Start - HeaderLength) + (ulong)(row * table.RowLength);
            return true;
        }
        return false;
    }

    /// <summary>
    /// v1.0.3: a row that is a single pointer to a row of another table (the
    /// game's sense rows point at its shared awareness rows). A pointer that
    /// misses those rows is dangling.
    /// </summary>
    internal void VerifyPointersAtRows(string componentName, string tableName, string label)
    {
        if (!ByName.TryGetValue(componentName, out var component) || component.RowCount == 0 || component.RowLength < 8) return;
        if (!ByName.TryGetValue(tableName, out var table) || table.RowLength == 0) return;
        ulong start = (ulong)(table.Start - HeaderLength);
        ulong stop = start + (ulong)(table.RowCount * table.RowLength);
        for (int row = 0; row < component.RowCount; row++)
        {
            ulong pointer = ReadU64(componentName, row, 0);
            if (pointer < start || pointer >= stop || (pointer - start) % (ulong)table.RowLength != 0)
                throw new SaveFormatException($"A {label} record points outside the save's {label} table, so the save was not kept.");
        }
    }

    internal static int AlignmentOf(int rowLength)
    {
        if (rowLength % 8 == 0) return 8;
        if (rowLength % 4 == 0) return 4;
        if (rowLength % 2 == 0) return 2;
        return 1;
    }

    internal static ulong AlignUp(ulong value, int align)
    {
        if (align <= 1) return value;
        ulong mask = (ulong)align - 1;
        return (value + mask) & ~mask;
    }

    /// <summary>
    /// Refuses a packed save when a heap pointer left its record or lost the
    /// alignment the game uses for that record.
    /// </summary>
    public void VerifyPackedHeapPointers()
    {
        var level = Require("core.v0.Level");
        ulong mapEnd = BinaryUtil.U64(Bytes, level.Start + 24);
        if (ByName.TryGetValue("game.shapeshift.v1.SharedShapeshiftComponent", out var shapeshift))
        {
            for (int row = 0; row < shapeshift.RowCount; row++)
            {
                ulong begin = ReadU64(shapeshift.Name, row, 0);
                ulong end = ReadU64(shapeshift.Name, row, 8);
                if (end < begin || end > DataSize || begin < mapEnd)
                    throw new SaveFormatException("A shapeshift record pointer left its heap record, so the save was not kept.");
                if (end - begin != 112 || begin % 8 != 0)
                    throw new SaveFormatException("A shapeshift record pointer drifted or lost its alignment, so the save was not kept.");
            }
        }

        var pairs = new List<(ulong Begin, ulong End)>();
        foreach (var table in Tables)
        {
            if (table.Name == "core.v0.EntityId" || table.RowLength < 16) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                var data = Row(table.Name, row);
                for (int off = 0; off + 16 <= data.Length; off += 8)
                {
                    ulong begin = BinaryUtil.U64(data, off);
                    ulong end = BinaryUtil.U64(data, off + 8);
                    if (begin == ulong.MaxValue || end <= begin || end > DataSize || begin < mapEnd) continue;
                    if (end - begin > 250000) continue;
                    pairs.Add((begin, end));
                }
            }
        }

        pairs.Sort((a, b) => a.Begin.CompareTo(b.Begin));
        for (int i = 1; i < pairs.Count; i++)
        {
            var previous = pairs[i - 1];
            var current = pairs[i];
            if (current.Begin == previous.Begin) continue;
            // A nested record sits entirely inside its parent. A drifted begin
            // lands inside the previous record and ends past it.
            if (current.Begin < previous.End && current.End > previous.End)
                throw new SaveFormatException("A heap pointer drifted off its record while the save was packed, so the save was not kept.");
        }
    }
}

internal static class NewAgePacker
{
    private const ulong None = ulong.MaxValue;

    public static byte[] Pack(NewAgeBlob blob)
    {
        int dataSize = checked((int)blob.DataSize);
        var structured = new bool[dataSize];
        Mark(structured, 0, 8);
        var level = blob.Require("core.v0.Level");
        ulong oldMapStart = BinaryUtil.U64(blob.Bytes, level.Start + 16);
        ulong oldMapEnd = BinaryUtil.U64(blob.Bytes, level.Start + 24);
        Mark(structured, oldMapStart, oldMapEnd);
        foreach (var table in blob.Tables)
        {
            ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
            Mark(structured, start, start + (ulong)(table.RowCount * table.RowLength));
            if (table.Owners == null || table.OwnerMapOffset < 0) continue;
            ulong begin = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset);
            ulong end = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset + 8);
            if (begin != None) Mark(structured, begin, end);
        }

        var found = Discover(blob, structured, dataSize, oldMapEnd);
        var blocks = Merge(found.Ranges);
        var spans = new List<SpanMove>();
        var output = new List<byte>(dataSize + 64);

        Write(output, blob.Bytes.AsSpan(NewAgeBlob.HeaderLength, 8));
        spans.Add(new SpanMove(0, 8, 0));

        var ordered = blob.Tables.OrderBy(table => table.Index).ToList();
        var newTableStart = new Dictionary<int, ulong>();
        ulong oldCursor = 8;
        bool packedOrder = true;
        foreach (var table in ordered)
        {
            ulong old = (ulong)(table.Start - NewAgeBlob.HeaderLength);
            if (old < oldCursor) packedOrder = false;
            int align = NewAgeBlob.AlignmentOf(table.RowLength);
            int oldPad = packedOrder && old >= oldCursor ? (int)(old - oldCursor) : -1;
            Pad(output, blob, align, oldCursor, oldPad);
            ulong neu = (ulong)output.Count;
            int bytes = table.RowCount * table.RowLength;
            Write(output, blob.Bytes.AsSpan(table.Start, bytes));
            newTableStart[table.Index] = neu;
            if (bytes > 0) spans.Add(new SpanMove(old, old + (ulong)bytes, neu));
            oldCursor = old + (ulong)bytes;
        }

        var newOwner = new Dictionary<int, (ulong Begin, ulong End)>();
        foreach (var table in ordered)
        {
            if (table.Owners == null) continue;
            ulong neu = (ulong)output.Count;
            var ownerBytes = new byte[table.Owners.Length * 4];
            for (int i = 0; i < table.Owners.Length; i++)
                BinaryUtil.WriteU32(ownerBytes, i * 4, (uint)table.Owners[i]);
            Write(output, ownerBytes);
            ulong oldBegin = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset);
            ulong oldEnd = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset + 8);
            newOwner[table.Index] = (neu, neu + (ulong)ownerBytes.Length);
            if (ownerBytes.Length > 0) spans.Add(new SpanMove(oldBegin, oldEnd, neu));
        }

        int oldMapPad = packedOrder && oldMapStart >= oldCursor ? (int)(oldMapStart - oldCursor) : -1;
        Pad(output, blob, 8, oldCursor, oldMapPad);
        ulong newMapStart = (ulong)output.Count;
        int mapBytes = checked((int)(oldMapEnd - oldMapStart));
        Write(output, blob.Bytes.AsSpan(NewAgeBlob.HeaderLength + (int)oldMapStart, mapBytes));
        spans.Add(new SpanMove(oldMapStart, oldMapEnd, newMapStart));
        ulong newMapEnd = (ulong)output.Count;

        var newBlocks = new List<SpanMove>();
        var arrayStarts = AlignedArrayStarts(blob);
        foreach (var block in blocks)
        {
            // A pool insert can leave a side block off the 8-byte grid. The game
            // writes these arrays aligned, and readers step through them by 8.
            Pad(output, blob, 8, 0, -1);
            ulong blockNew = (ulong)output.Count;
            ulong cursor = block.Begin;
            ulong spanOld = cursor;
            ulong spanNew = blockNew;
            while (cursor < block.End)
            {
                if (cursor != block.Begin && arrayStarts.Contains(cursor) && output.Count % 8 != 0)
                {
                    spans.Add(new SpanMove(spanOld, cursor, spanNew));
                    Pad(output, blob, 8, 0, -1);
                    spanOld = cursor;
                    spanNew = (ulong)output.Count;
                }
                ulong next = block.End;
                foreach (ulong start in arrayStarts)
                {
                    if (start > cursor && start < next) next = start;
                }
                Write(output, blob.ReadData(cursor, (int)(next - cursor)));
                cursor = next;
            }
            spans.Add(new SpanMove(spanOld, block.End, spanNew));
            newBlocks.Add(new SpanMove(block.Begin, block.End, blockNew));
        }
        Pad(output, blob, 8, 0, -1);

        byte[] data = output.ToArray();
        var keyMask = RangeMask(dataSize, blob.ContainerKeyRanges());
        var ownerMask = RangeMask(dataSize, blob.OwnerArrayRanges());
        // v1.2.0: portrait images count as payload here too, so no window inside one is rewritten.
        var stringMask = RangeMask(dataSize, found.StringRanges.Concat(blob.PayloadRanges()).ToList());
        var guidSites = InlineGuidSites(blob, dataSize);
        var plainSites = blob.NonPointerSites();
        var allocations = AllocationIndex.Build(blob, found);
        var spanIndex = SpanIndex.Build(spans);
        var known = blob.KnownPointerSites();
        foreach (ulong site in found.PointerSites)
            known.Add(site);
        var knownMask = blob.PointerByteMask(known);
        var shortMask = blob.ShortTableMask();

        foreach (var table in ordered)
        {
            if (table.Name == "core.v0.EntityId" || table.RowLength < 8) continue;
            ulong oldStart = (ulong)(table.Start - NewAgeBlob.HeaderLength);
            ulong newStart = newTableStart[table.Index];
            for (int row = 0; row < table.RowCount; row++)
            {
                for (int off = 0; off + 8 <= table.RowLength; off += 8)
                {
                    ulong oldSite = oldStart + (ulong)(row * table.RowLength + off);
                    RewriteSite(data, spanIndex, found, allocations, keyMask, ownerMask, stringMask, guidSites, plainSites, oldSite, newStart + (ulong)(row * table.RowLength + off));
                }
            }
        }

        foreach (var block in newBlocks)
        {
            for (ulong oldSite = block.OldStart; oldSite + 8 <= block.OldEnd; oldSite += 1)
            {
                bool aligned = oldSite % 8 == 0 || (oldSite - block.OldStart) % 8 == 0;
                if (!aligned) continue;
                if (!known.Contains(oldSite) && OverlapsMask(knownMask, oldSite)) continue;
                if (OverlapsMask(shortMask, oldSite)) continue;
                RewriteSite(data, spanIndex, found, allocations, keyMask, ownerMask, stringMask, guidSites, plainSites, oldSite, spanIndex.Map(oldSite));
            }
        }

        var rewriteSites = new HashSet<ulong>(found.PointerSites);
        foreach (ulong site in blob.LivePointerSites())
            rewriteSites.Add(site);

        foreach (ulong oldSite in rewriteSites)
        {
            // The aligned passes already rewrote these. Running them again would
            // map a pointer that no longer holds its old value.
            if (oldSite % 8 == 0) continue;
            bool blockAligned = false;
            foreach (var block in newBlocks)
            {
                if (oldSite < block.OldStart || oldSite + 8 > block.OldEnd) continue;
                if ((oldSite - block.OldStart) % 8 == 0) blockAligned = true;
            }
            if (blockAligned) continue;
            bool inTable = false;
            foreach (var table in ordered)
            {
                ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
                ulong end = start + (ulong)(table.RowCount * table.RowLength);
                if (oldSite >= start && oldSite < end) inTable = true;
            }
            if (inTable) continue;
            if (OverlapsMask(shortMask, oldSite)) continue;
            ulong newSite = spanIndex.Map(oldSite);
            RewriteSite(blob, data, spanIndex, found, allocations, keyMask, ownerMask, stringMask, guidSites, plainSites, oldSite, newSite);
        }

        RewriteBounds(blob, data, spanIndex, newTableStart);

        ulong levelNew = newTableStart[level.Index];
        var ids = blob.Require("core.v0.EntityId");
        ulong idsNew = newTableStart[ids.Index];
        BinaryUtil.WriteU64(data, (int)levelNew, idsNew);
        BinaryUtil.WriteU64(data, (int)levelNew + 8, idsNew + (ulong)blob.Entities.Count * 16);
        BinaryUtil.WriteU64(data, (int)levelNew + 16, newMapStart);
        BinaryUtil.WriteU64(data, (int)levelNew + 24, newMapEnd);

        int slots = mapBytes / 32;
        for (int slot = 0; slot < slots; slot++)
        {
            int at = (int)newMapStart + slot * 32;
            if (BinaryUtil.U64(data, at) == None) continue;
            int tableIndex = checked((int)BinaryUtil.U64(data, at + 16));
            if (!newOwner.TryGetValue(tableIndex, out var owners))
                throw new SaveFormatException("The owner map names a table with no owner list, so the save was not kept.");
            BinaryUtil.WriteU64(data, at, owners.Begin);
            BinaryUtil.WriteU64(data, at + 8, owners.End);
        }

        int nameSize = (int)BinaryUtil.U32(blob.Bytes, 32);
        int tail = blob.BlobLength - NewAgeBlob.HeaderLength - dataSize;
        var result = new byte[NewAgeBlob.HeaderLength + data.Length + tail];
        Buffer.BlockCopy(blob.Bytes, 0, result, 0, NewAgeBlob.HeaderLength);
        Buffer.BlockCopy(data, 0, result, NewAgeBlob.HeaderLength, data.Length);
        Buffer.BlockCopy(blob.Bytes, NewAgeBlob.HeaderLength + dataSize, result, NewAgeBlob.HeaderLength + data.Length, tail);
        BinaryUtil.WriteU64(result, 16, (ulong)data.Length);
        int recordsAt = NewAgeBlob.HeaderLength + data.Length + nameSize;
        foreach (var table in ordered)
            BinaryUtil.WriteU64(result, recordsAt + table.Index * 48 + 40, newTableStart[table.Index]);
        BinaryUtil.WriteU64(result, 8, Checksums.NewAge(result.AsSpan(NewAgeBlob.HeaderLength)));
        return result;
    }

    /// <summary>
    /// v1.0.3: the plain names the character block points at (a pointer
    /// followed by a length), found the same way packing finds the side data
    /// it keeps. Adding items never removes one of these, so a name that is
    /// missing afterwards was overwritten or dropped.
    /// </summary>
    public static HashSet<string> ReferencedTexts(NewAgeBlob blob)
    {
        int dataSize = checked((int)blob.DataSize);
        var structured = new bool[dataSize];
        Mark(structured, 0, 8);
        var level = blob.Require("core.v0.Level");
        ulong mapStart = BinaryUtil.U64(blob.Bytes, level.Start + 16);
        ulong mapEnd = BinaryUtil.U64(blob.Bytes, level.Start + 24);
        Mark(structured, mapStart, mapEnd);
        foreach (var table in blob.Tables)
        {
            ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
            Mark(structured, start, start + (ulong)(table.RowCount * table.RowLength));
            if (table.Owners == null || table.OwnerMapOffset < 0) continue;
            ulong begin = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset);
            ulong end = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset + 8);
            if (begin != None) Mark(structured, begin, end);
        }
        var found = Discover(blob, structured, dataSize, mapEnd);
        var texts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (begin, end) in found.StringRanges)
        {
            var bytes = blob.ReadData(begin, (int)(end - begin)).ToArray();
            int length = bytes.Length;
            while (length > 0 && bytes[length - 1] == 0) length--;
            if (length < 4) continue;
            bool plain = true, letter = false;
            for (int i = 0; i < length; i++)
            {
                byte b = bytes[i];
                if (b < 32 || b > 126) { plain = false; break; }
                if ((b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z')) letter = true;
            }
            if (plain && letter) texts.Add(System.Text.Encoding.ASCII.GetString(bytes, 0, length));
        }
        return texts;
    }

    /// <summary>v1.0.3: refuses the save when a name the block pointed at before an item batch is gone.</summary>
    public static void VerifyTextsKept(HashSet<string> before, NewAgeBlob blob)
    {
        var after = ReferencedTexts(blob);
        foreach (string text in before)
        {
            if (!after.Contains(text))
                throw new SaveFormatException("A name the save already had was lost while items were added, so the save was not kept.");
        }
    }

    public static void VerifyNoOrphanData(NewAgeBlob blob, ulong mapEnd)
    {
        int dataSize = checked((int)blob.DataSize);
        var structured = new bool[dataSize];
        Mark(structured, 0, 8);
        var level = blob.Require("core.v0.Level");
        ulong mapStart = BinaryUtil.U64(blob.Bytes, level.Start + 16);
        Mark(structured, mapStart, mapEnd);
        foreach (var table in blob.Tables)
        {
            ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
            Mark(structured, start, start + (ulong)(table.RowCount * table.RowLength));
            if (table.Owners == null || table.OwnerMapOffset < 0) continue;
            ulong begin = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset);
            ulong end = BinaryUtil.U64(blob.Bytes, table.OwnerMapOffset + 8);
            if (begin != None) Mark(structured, begin, end);
        }

        var found = Discover(blob, structured, dataSize, mapEnd);
        var live = (bool[])structured.Clone();
        foreach (var range in found.Ranges)
            Mark(live, range.Begin, range.End);

        // Alignment gaps between tables and in front of the owner map are part of the game layout.
        var ordered = blob.Tables.OrderBy(table => table.Start).ToList();
        ulong cursor = 8;
        foreach (var table in ordered)
        {
            ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
            Mark(live, cursor, start);
            cursor = start + (ulong)(table.RowCount * table.RowLength);
        }
        Mark(live, cursor, mapStart);

        int gapStart = -1;
        for (int i = 0; i <= dataSize; i++)
        {
            bool gap = i < dataSize && !live[i];
            if (gap && gapStart < 0) gapStart = i;
            if (!gap && gapStart >= 0)
            {
                int length = i - gapStart;
                if (length >= 8 && (ulong)gapStart >= mapEnd)
                    throw new SaveFormatException("The character block still contains data that nothing points at, so the save was not kept.");
                if (length >= 8)
                    throw new SaveFormatException("The character block has a gap outside the game's layout, so the save was not kept.");
                gapStart = -1;
            }
        }
    }

    private static Discovery Discover(NewAgeBlob blob, bool[] structured, int dataSize, ulong sideStart)
    {
        var ranges = new List<(ulong Begin, ulong End)>();
        var endSites = new Dictionary<ulong, (ulong Begin, ulong End)>();
        var stringRanges = new List<(ulong Begin, ulong End)>();
        var pointerSites = new HashSet<ulong>();

        void Consider(ulong begin, ulong end, ulong endSite)
        {
            if (begin == None || end <= begin || end - begin > 250000) return;
            if (begin < sideStart) return;
            if (Overlaps(structured, begin, end, dataSize)) return;
            ranges.Add((begin, end));
            if (endSite != None)
            {
                endSites[endSite] = (begin, end);
                pointerSites.Add(endSite - 8);
                pointerSites.Add(endSite);
            }
        }

        void Scan(ReadOnlySpan<byte> data, ulong dataAt, int step)
        {
            for (int off = 0; off + 16 <= data.Length; off += step)
            {
                ulong begin = BinaryUtil.U64(data, off);
                ulong end = BinaryUtil.U64(data, off + 8);
                Consider(begin, end, dataAt + (ulong)off + 8);
            }
            for (int off = 0; off + 12 <= data.Length; off += step)
            {
                ulong ptr = BinaryUtil.U64(data, off);
                uint len = BinaryUtil.U32(data, off + 8);
                if (len == 0 || len > 512 || ptr < sideStart || ptr > (ulong)dataSize || len > (ulong)dataSize - ptr) continue;
                if (Overlaps(structured, ptr, ptr + len, dataSize)) continue;
                if (!LooksLikeText(blob, ptr, len)) continue;
                ranges.Add((ptr, ptr + len));
                stringRanges.Add((ptr, ptr + len));
                pointerSites.Add(dataAt + (ulong)off);
            }
        }

        foreach (var table in blob.Tables)
        {
            if (table.Name == "core.v0.EntityId") continue;
            ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
            for (int row = 0; row < table.RowCount; row++)
                Scan(blob.Row(table.Name, row), start + (ulong)(row * table.RowLength), 8);
        }

        // Each inventory keeps its own 8-byte data record. The component row is
        // a pointer plus a marker, not a begin/end pair, so the scan above does
        // not see the record. A newly cloned bag inventory appends its record
        // past the existing side data, and packing would otherwise drop it.
        if (blob.ByName.TryGetValue("game.inventory.v4.DataComponent", out var inventoryData) && inventoryData.RowLength >= 8)
        {
            ulong start = (ulong)(inventoryData.Start - NewAgeBlob.HeaderLength);
            for (int row = 0; row < inventoryData.RowCount; row++)
            {
                ulong site = start + (ulong)(row * inventoryData.RowLength);
                ulong pointer = BinaryUtil.U64(blob.Row(inventoryData.Name, row), 0);
                if (pointer == None || pointer + 8 > (ulong)dataSize || pointer < sideStart) continue;
                if (Overlaps(structured, pointer, pointer + 8, dataSize)) continue;
                ranges.Add((pointer, pointer + 8));
                pointerSites.Add(site);
            }
        }

        // v1.2.0: a visual row names its record with a pointer at +32 and a byte length at +40, not a
        // begin/end pair. Text records are found by the text scan above, but a binary record (the
        // custom character's visual in Tav Blighted Village, 88 bytes) was not, so packing dropped it
        // and the pointer was left aiming past the end of the data. The record is kept as a payload.
        foreach (var (ptr, end, site) in blob.VisualRecords())
        {
            if (Overlaps(structured, ptr, end, dataSize)) continue;
            ranges.Add((ptr, end));
            stringRanges.Add((ptr, end));
            pointerSites.Add(site);
        }

        for (int pass = 0; pass < 8; pass++)
        {
            int before = ranges.Count;
            foreach (var range in ranges.ToList())
                Scan(blob.ReadData(range.Begin, (int)(range.End - range.Begin)), range.Begin, 8);
            if (ranges.Count == before) break;
        }

        // A pool insert can move a pointer inside a range without moving the
        // range start. Those pointers no longer sit on the range's 8-byte grid.
        for (int pass = 0; pass < 4; pass++)
        {
            int before = ranges.Count;
            foreach (var range in ranges.ToList())
                Scan(blob.ReadData(range.Begin, (int)(range.End - range.Begin)), range.Begin, 1);
            if (ranges.Count == before) break;
        }

        return new Discovery(ranges, endSites, stringRanges, pointerSites);
    }

    private static HashSet<ulong> AlignedArrayStarts(NewAgeBlob blob)
    {
        var starts = new HashSet<ulong>();
        void Add(string tableName, int offset)
        {
            if (!blob.ByName.TryGetValue(tableName, out var table) || table.RowLength < offset + 16) return;
            for (int row = 0; row < table.RowCount; row++)
            {
                var data = blob.Row(tableName, row);
                ulong begin = BinaryUtil.U64(data, offset);
                ulong end = BinaryUtil.U64(data, offset + 8);
                if (begin != None && end > begin && end <= blob.DataSize)
                    starts.Add(begin);
            }
        }

        Add("game.inventory.v1.ContainerComponent", 0);
        Add("game.inventory.v1.ContainerComponent", 16);
        Add("game.inventory.v0.OwnerComponent", 0);
        Add("game.v0.IsCurrentOwnerComponent", 0);
        Add("game.v0.IsLatestOwnerComponent", 0);
        Add("game.v0.IsOriginalOwnerComponent", 0);
        Add("game.inventory.v0.Stack", 0);
        Add("game.inventory.v0.Stack", 16);
        Add("game.progression.v3.LevelUpComponent", 0);
        Add("game.character_creation.v3.LevelUpComponent", 0);
        Add("game.icons.v2.Component", 0);
        Add("game.display_names.v2.Component", 0);
        Add("game.shapeshift.v1.SharedShapeshiftComponent", 0);
        foreach (var (begin, end) in blob.SidePointerRanges())
        {
            if (end > begin && (end - begin) % 8 == 0)
                starts.Add(begin);
        }
        return starts;
    }

    private static List<(ulong Begin, ulong End)> Merge(List<(ulong Begin, ulong End)> ranges)
    {
        ranges.Sort((a, b) => a.Begin.CompareTo(b.Begin));
        var blocks = new List<(ulong Begin, ulong End)>();
        foreach (var range in ranges)
        {
            // Keep overlapping ranges together, but do not carry an old hole
            // into the packed block. Alignment padding is added while writing.
            if (blocks.Count == 0 || range.Begin > blocks[^1].End)
                blocks.Add(range);
            else if (range.End > blocks[^1].End)
                blocks[^1] = (blocks[^1].Begin, range.End);
        }
        return blocks;
    }

    private static void RewriteBounds(
        NewAgeBlob blob,
        byte[] data,
        SpanIndex spans,
        Dictionary<int, ulong> newTableStart)
    {
        foreach (var (tableName, offset) in BoundFields())
        {
            if (!blob.ByName.TryGetValue(tableName, out var table) || table.RowLength < offset + 16) continue;
            ulong oldStart = (ulong)(table.Start - NewAgeBlob.HeaderLength);
            ulong newStart = newTableStart[table.Index];
            for (int row = 0; row < table.RowCount; row++)
            {
                ulong oldBeginSite = oldStart + (ulong)(row * table.RowLength + offset);
                ulong begin = BinaryUtil.U64(blob.Bytes, NewAgeBlob.HeaderLength + (int)oldBeginSite);
                ulong end = BinaryUtil.U64(blob.Bytes, NewAgeBlob.HeaderLength + (int)oldBeginSite + 8);
                if (begin == None || end < begin) continue;
                ulong mappedBegin = spans.Map(begin);
                ulong newBeginSite = newStart + (ulong)(row * table.RowLength + offset);
                BinaryUtil.WriteU64(data, (int)newBeginSite, mappedBegin);
                BinaryUtil.WriteU64(data, (int)newBeginSite + 8, mappedBegin + (end - begin));
            }
        }
    }

    private static (string Table, int Offset)[] BoundFields() =>
    [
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
        ("game.passives.v0.ToggledPassivesComponent", 16),
        ("game.character_creation.v2.AbilityBonusSelector", 24),
        ("game.character_creation.v2.AbilityBonusSelector", 40),
        ("game.character_creation.v2.SkillSelector", 24),
        ("game.character_creation.v2.SpellSelector", 24),
        ("game.character_creation.v2.SpellSelector", 40),
        ("game.character_creation.v2.PassiveSelector", 24),
        ("game.character_creation.v2.PassiveSelector", 40),
        ("game.character_creation.v2.SkillExpertiseSelector", 24),
        ("game.character_creation.v2.AbilitySelector", 24),
        ("game.character_creation.v2.EquipmentSelector", 24)
    ];

    private static void RewriteSite(
        byte[] data,
        SpanIndex spans,
        Discovery found,
        AllocationIndex allocations,
        bool[] keyMask,
        bool[] ownerMask,
        bool[] stringMask,
        HashSet<ulong> guidSites,
        HashSet<ulong> plainSites,
        ulong oldSite,
        ulong newSite)
    {
        RewriteSite(null, data, spans, found, allocations, keyMask, ownerMask, stringMask, guidSites, plainSites, oldSite, newSite);
    }

    private static void RewriteSite(
        NewAgeBlob? blob,
        byte[] data,
        SpanIndex spans,
        Discovery found,
        AllocationIndex allocations,
        bool[] keyMask,
        bool[] ownerMask,
        bool[] stringMask,
        HashSet<ulong> guidSites,
        HashSet<ulong> plainSites,
        ulong oldSite,
        ulong newSite)
    {
        if (newSite + 8 > (ulong)data.Length) return;
        if (OverlapsMask(keyMask, oldSite) || OverlapsMask(ownerMask, oldSite) || guidSites.Contains(oldSite)) return;
        if (OverlapsPlain(plainSites, oldSite)) return;
        if (InsideMask(stringMask, oldSite)) return;
        // An earlier aligned write can overlap an unaligned pointer. Read the
        // original bytes so that pointer is mapped from the value the save had.
        ulong value = blob == null
            ? BinaryUtil.U64(data, (int)newSite)
            : BinaryUtil.U64(blob.Bytes, NewAgeBlob.HeaderLength + (int)oldSite);
        ulong mapped = MapValue(spans, found, allocations, oldSite, value);
        if (mapped != value)
            BinaryUtil.WriteU64(data, (int)newSite, mapped);
    }

    private static ulong MapValue(SpanIndex spans, Discovery found, AllocationIndex allocations, ulong oldSite, ulong value)
    {
        if (value == 0 || value == None) return value;
        if (found.EndSites.TryGetValue(oldSite, out var pair) && pair.End == value)
        {
            ulong mappedBegin = spans.Map(pair.Begin);
            return mappedBegin + (pair.End - pair.Begin);
        }
        if (!found.PointerSites.Contains(oldSite) && !allocations.Contains(value))
            return value;
        return spans.Map(value);
    }

    private static HashSet<ulong> InlineGuidSites(NewAgeBlob blob, int dataSize)
    {
        var guids = new HashSet<GuidKey>();
        var ids = blob.Require("core.v0.EntityId");
        for (int row = 0; row < ids.RowCount; row++)
            guids.Add(GuidKey.Read(blob.Row(ids.Name, row)));

        var sites = new HashSet<ulong>();
        for (int i = 0; i + 16 <= dataSize; i++)
        {
            if (!guids.Contains(GuidKey.Read(blob.Bytes.AsSpan(NewAgeBlob.HeaderLength + i, 16)))) continue;
            sites.Add((ulong)i);
            if (i + 8 < dataSize) sites.Add((ulong)(i + 8));
        }
        return sites;
    }

    private static bool LooksLikeText(NewAgeBlob blob, ulong ptr, uint len)
    {
        if (ptr > blob.DataSize || len > blob.DataSize - ptr) return false;
        bool visible = false;
        for (int i = 0; i < (int)len; i++)
        {
            byte b = blob.Bytes[NewAgeBlob.HeaderLength + (int)ptr + i];
            if (b != 0 && (b < 32 || b > 126)) return false;
            if (b >= 32 && b <= 126) visible = true;
        }
        return visible;
    }

    private static bool Overlaps(bool[] structured, ulong begin, ulong end, int dataSize)
    {
        if (end > (ulong)dataSize || begin >= end) return true;
        for (ulong i = begin; i < end; i++)
            if (structured[i]) return true;
        return false;
    }

    private static bool[] RangeMask(int size, List<(ulong Begin, ulong End)> ranges)
    {
        var mask = new bool[size];
        foreach (var (begin, end) in ranges)
        {
            if (end <= begin || begin >= (ulong)size) continue;
            int from = (int)begin;
            int to = (int)Math.Min(end, (ulong)size);
            for (int i = from; i < to; i++)
                mask[i] = true;
        }
        return mask;
    }

    private static bool OverlapsPlain(HashSet<ulong> plain, ulong site)
    {
        for (ulong i = site; i < site + 8; i++)
            if (plain.Contains(i)) return true;
        return false;
    }

    private static bool OverlapsMask(bool[] mask, ulong site)
    {
        if (site >= (ulong)mask.Length) return false;
        int from = (int)site;
        int to = (int)Math.Min((ulong)mask.Length, site + 8);
        for (int i = from; i < to; i++)
        {
            if (mask[i]) return true;
        }
        return false;
    }

    private static bool InsideMask(bool[] mask, ulong site) =>
        site < (ulong)mask.Length && mask[site];

    private static void Mark(bool[] map, ulong begin, ulong end)
    {
        if (end > (ulong)map.Length) end = (ulong)map.Length;
        for (ulong i = begin; i < end; i++) map[i] = true;
    }

    private static void Pad(List<byte> output, NewAgeBlob blob, int align, ulong oldPadStart, int oldPad)
    {
        int need = align <= 1 ? 0 : (align - output.Count % align) % align;
        if (need == 0) return;
        if (oldPad == need && oldPadStart + (ulong)need <= blob.DataSize)
        {
            for (int i = 0; i < need; i++)
                output.Add(blob.Bytes[NewAgeBlob.HeaderLength + (int)oldPadStart + i]);
            return;
        }
        for (int i = 0; i < need; i++) output.Add(0);
    }

    private static void Write(List<byte> output, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++) output.Add(data[i]);
    }

    private readonly record struct SpanMove(ulong OldStart, ulong OldEnd, ulong NewStart);
    private sealed record Discovery(
        List<(ulong Begin, ulong End)> Ranges,
        Dictionary<ulong, (ulong Begin, ulong End)> EndSites,
        List<(ulong Begin, ulong End)> StringRanges,
        HashSet<ulong> PointerSites);

    private readonly struct GuidKey : IEquatable<GuidKey>
    {
        private readonly ulong _low;
        private readonly ulong _high;

        private GuidKey(ulong low, ulong high)
        {
            _low = low;
            _high = high;
        }

        public static GuidKey Read(ReadOnlySpan<byte> bytes) =>
            new(BinaryUtil.U64(bytes, 0), BinaryUtil.U64(bytes, 8));

        public bool Equals(GuidKey other) => _low == other._low && _high == other._high;
        public override bool Equals(object? obj) => obj is GuidKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(_low, _high);
    }

    private sealed class AllocationIndex
    {
        private readonly HashSet<ulong> _begins;
        private readonly ulong _idStart;
        private readonly ulong _idEnd;
        private readonly List<(ulong Start, ulong End, int RowLength)> _tables;

        private AllocationIndex(HashSet<ulong> begins, ulong idStart, ulong idEnd, List<(ulong Start, ulong End, int RowLength)> tables)
        {
            _begins = begins;
            _idStart = idStart;
            _idEnd = idEnd;
            _tables = tables;
        }

        public static AllocationIndex Build(NewAgeBlob blob, Discovery found)
        {
            var begins = new HashSet<ulong>();
            foreach (var range in found.Ranges)
                begins.Add(range.Begin);
            var ids = blob.Require("core.v0.EntityId");
            ulong idStart = (ulong)(ids.Start - NewAgeBlob.HeaderLength);
            ulong idEnd = idStart + (ulong)ids.RowCount * 16;
            var tables = new List<(ulong Start, ulong End, int RowLength)>();
            foreach (var table in blob.Tables)
            {
                if (table.RowLength <= 0 || table.RowCount == 0) continue;
                ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
                tables.Add((start, start + (ulong)(table.RowCount * table.RowLength), table.RowLength));
            }
            return new AllocationIndex(begins, idStart, idEnd, tables);
        }

        public bool Contains(ulong value)
        {
            if (_begins.Contains(value)) return true;
            if (value >= _idStart && value < _idEnd && (value - _idStart) % 16 == 0) return true;
            foreach (var table in _tables)
            {
                if (value >= table.Start && value < table.End && (value - table.Start) % (ulong)table.RowLength == 0)
                    return true;
            }
            return false;
        }
    }

    private sealed class SpanIndex
    {
        private readonly List<SpanMove> _ordered;
        private readonly List<SpanMove> _original;
        private readonly bool _disjoint;

        private SpanIndex(List<SpanMove> ordered, List<SpanMove> original, bool disjoint)
        {
            _ordered = ordered;
            _original = original;
            _disjoint = disjoint;
        }

        public static SpanIndex Build(List<SpanMove> spans)
        {
            var ordered = spans.OrderBy(span => span.OldStart).ToList();
            bool disjoint = true;
            for (int i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].OldStart < ordered[i - 1].OldEnd)
                {
                    disjoint = false;
                    break;
                }
            }
            return new SpanIndex(ordered, spans, disjoint);
        }

        public ulong Map(ulong value)
        {
            if (!_disjoint)
            {
                foreach (var span in _original)
                {
                    if (value >= span.OldStart && value < span.OldEnd)
                        return span.NewStart + (value - span.OldStart);
                }
                return value;
            }

            int low = 0;
            int high = _ordered.Count - 1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                var span = _ordered[mid];
                if (value < span.OldStart) high = mid - 1;
                else if (value >= span.OldEnd) low = mid + 1;
                else return span.NewStart + (value - span.OldStart);
            }
            return value;
        }
    }
}
