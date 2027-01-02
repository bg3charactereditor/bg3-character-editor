namespace Bg3Editor.Core;

public sealed partial class NewAgeBlob
{
    /// <summary>
    /// Adds an empty unowned table (rows reached only by pointers, no owner map) when a verified
    /// level-up needs a table this save does not have yet. The table record (type hash, row size,
    /// version) is copied from a game-made save that has the table.
    /// </summary>
    public void EnsureUnownedTable(string name, int rowLength, ulong hash, uint version)
    {
        if (ByName.TryGetValue(name, out var existing))
        {
            if (existing.RowLength != rowLength)
                throw new SaveFormatException($"The '{name}' table has a different row size than the verified one.");
            return;
        }
        if (rowLength <= 0)
            throw new SaveFormatException($"The '{name}' table has no verified row size.");

        FlushDeferredRelocate();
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
        BinaryUtil.WriteU32(Bytes, recordAt + 28, version);
        BinaryUtil.WriteU64(Bytes, recordAt + 32, 0);
        BinaryUtil.WriteU64(Bytes, recordAt + 40, 0);

        BlobLength += added;
        BinaryUtil.WriteU32(Bytes, 32, (uint)(nameSize + nameBytes.Length));
        BinaryUtil.WriteU64(Bytes, 24, BinaryUtil.U64(Bytes, 24) + (ulong)added);
        BinaryUtil.WriteU16(Bytes, 36, (ushort)(tableCount + 1));

        var table = new NewAgeTable
        {
            Name = name,
            RowLength = rowLength,
            RowCount = 0,
            Start = HeaderLength,
            Index = tableCount,
            DirectoryOffset = recordAt,
            Capacity = 0,
            OwnerMapOffset = -1,
            Owners = null,
            OwnerCapacity = 0
        };
        Tables.Add(table);
        ByName[name] = table;
        ShiftDirectory(0);
        MarkChanged();
    }
}
