using System.IO.Compression;
using System.Text;
using K4os.Compression.LZ4;
using ZstdSharp;

namespace Bg3Editor.Core;

public enum CompressionMethod
{
    None = 0,
    Zlib = 1,
    Lz4 = 2,
    Zstd = 3
}

public sealed class PackageFile
{
    public required string Name { get; init; }
    public required CompressionMethod Method { get; init; }
    public required byte Flags { get; init; }
    public required byte[] Uncompressed { get; set; }
    public required byte[] OriginalCompressed { get; init; }
    public required long OriginalOffset { get; init; }
    public bool Replaced { get; set; }
}

/// <summary>
/// Baldur's Gate 3 .lsv package, LSPK version 18.
/// </summary>
public sealed class LspkPackage
{
    public const int HeaderLength = 40;
    public const uint Version = 18;
    private const int EntryLength = 272;
    private const int Align = 64;
    private const byte PadByte = 0xAD;

    public byte Flags { get; private set; }
    public byte Priority { get; private set; }
    public byte[] StoredMd5 { get; private set; } = new byte[16];
    public List<PackageFile> Files { get; } = new();
    public List<PackageFile> FilesInDiskOrder => Files.OrderBy(f => f.OriginalOffset).ToList();

    public static LspkPackage Read(string path) => Read(File.ReadAllBytes(path));

    /// <summary>
    /// Reads the package header and file list without unpacking the save.
    /// The full package checksum is checked later, when the save is opened.
    /// </summary>
    public static PackageIndex ReadIndex(string path) => PackageIndex.Read(path);

    public static LspkPackage Read(byte[] data)
    {
        if (data.Length < HeaderLength || data[0] != (byte)'L' || data[1] != (byte)'S' || data[2] != (byte)'P' || data[3] != (byte)'K')
            throw new SaveFormatException("This file is not a Baldur's Gate 3 save package.");

        uint version = BinaryUtil.U32(data, 4);
        if (version != Version)
            throw new SaveFormatException($"This save uses package version {version}, which this editor does not support.");

        ulong fileListOffset = BinaryUtil.U64(data, 8);
        uint fileListSize = BinaryUtil.U32(data, 16);
        if (fileListOffset + fileListSize > (ulong)data.Length || fileListSize < 8)
            throw new SaveFormatException("The save's file list is damaged.");

        var package = new LspkPackage
        {
            Flags = data[20],
            Priority = data[21]
        };
        Array.Copy(data, 22, package.StoredMd5, 0, 16);

        var list = data.AsSpan((int)fileListOffset, (int)fileListSize);
        uint count = BinaryUtil.U32(list, 0);
        uint compressedSize = BinaryUtil.U32(list, 4);
        if (8 + compressedSize > fileListSize)
            throw new SaveFormatException("The save's file list is damaged.");

        var entries = new byte[checked((int)count * EntryLength)];
        int decoded = LZ4Codec.Decode(list.Slice(8, (int)compressedSize), entries);
        if (decoded != entries.Length)
            throw new SaveFormatException("The save's file list could not be read.");

        var files = new PackageFile[count];
        try
        {
            Parallel.For(0, (int)count, i =>
            {
            var entry = entries.AsSpan(i * EntryLength, EntryLength);
            string name = BinaryUtil.ReadCString(entry.Slice(0, 256));
            ulong offset = BinaryUtil.U32(entry, 256) | ((ulong)BinaryUtil.U16(entry, 260) << 32);
            byte flags = entry[263];
            uint sizeOnDisk = BinaryUtil.U32(entry, 264);
            uint uncompressedSize = BinaryUtil.U32(entry, 268);
            var method = (CompressionMethod)(flags & 0x0f);
            if (offset + sizeOnDisk > (ulong)data.Length)
                throw new SaveFormatException($"The save file '{name}' is damaged.");

            var compressed = data.AsSpan((int)offset, (int)sizeOnDisk).ToArray();
            var uncompressed = Decompress(name, method, compressed, uncompressedSize);
                files[i] = new PackageFile
                {
                    Name = name,
                    Method = method,
                    Flags = flags,
                    Uncompressed = uncompressed,
                    OriginalCompressed = compressed,
                    OriginalOffset = (long)offset
                };
            });
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
        {
            throw ex.InnerExceptions[0];
        }
        package.Files.AddRange(files);

        var computed = Checksums.PackageMd5(package.FilesInDiskOrder.Select(f => f.Uncompressed));
        if (!computed.AsSpan().SequenceEqual(package.StoredMd5))
            throw new SaveFormatException("This save's package checksum does not match its contents, so it was left unchanged.");

        return package;
    }

    public PackageFile Require(string name) =>
        Files.FirstOrDefault(f => f.Name == name)
        ?? throw new SaveFormatException($"This save is missing {name}.");

    public PackageFile? Find(string name) => Files.FirstOrDefault(f => f.Name == name);

    public bool UsesZlib => Files.Any(f => f.Method == CompressionMethod.Zlib);

    public void Replace(string name, byte[] uncompressed)
    {
        var file = Require(name);
        file.Uncompressed = uncompressed;
        file.Replaced = true;
    }

    public void Remove(string name)
    {
        var file = Require(name);
        Files.Remove(file);
    }

    public byte[] Write()
    {
        var diskOrder = FilesInDiskOrder;
        using var output = new MemoryStream();
        output.Write(new byte[HeaderLength]);

        var written = new List<(PackageFile File, long Offset, byte[] Compressed)>();
        foreach (var file in diskOrder)
        {
            byte[] compressed = file.Replaced
                ? Compress(file.Name, file.Method, file.Uncompressed, file.Flags)
                : file.OriginalCompressed;

            long offset = output.Position;
            output.Write(compressed);
            written.Add((file, offset, compressed));

            long relative = output.Position - HeaderLength;
            int pad = (int)((Align - (relative % Align)) % Align);
            for (int i = 0; i < pad; i++) output.WriteByte(PadByte);
        }

        long fileListOffset = output.Position;
        var entryBytes = new byte[Files.Count * EntryLength];
        var byName = written.ToDictionary(w => w.File.Name, w => w);
        for (int i = 0; i < Files.Count; i++)
        {
            var file = Files[i];
            var placed = byName[file.Name];
            var entry = entryBytes.AsSpan(i * EntryLength, EntryLength);
            var nameBytes = Encoding.UTF8.GetBytes(file.Name);
            if (nameBytes.Length >= 256) throw new SaveFormatException("A file name inside the save is too long.");
            nameBytes.CopyTo(entry);
            BinaryUtil.WriteU32(entry, 256, (uint)(placed.Offset & 0xffffffff));
            BinaryUtil.WriteU16(entry, 260, (ushort)(placed.Offset >> 32));
            entry[262] = 0;
            entry[263] = file.Flags;
            BinaryUtil.WriteU32(entry, 264, (uint)placed.Compressed.Length);
            BinaryUtil.WriteU32(entry, 268, (uint)file.Uncompressed.Length);
        }

        var compressedList = new byte[LZ4Codec.MaximumOutputSize(entryBytes.Length)];
        int listSize = LZ4Codec.Encode(entryBytes, compressedList);
        if (listSize <= 0) throw new SaveFormatException("Could not write the save's file list.");

        Span<byte> listHeader = stackalloc byte[8];
        BinaryUtil.WriteU32(listHeader, 0, (uint)Files.Count);
        BinaryUtil.WriteU32(listHeader, 4, (uint)listSize);
        output.Write(listHeader);
        output.Write(compressedList, 0, listSize);

        var result = output.ToArray();
        result[0] = (byte)'L'; result[1] = (byte)'S'; result[2] = (byte)'P'; result[3] = (byte)'K';
        BinaryUtil.WriteU32(result, 4, Version);
        BinaryUtil.WriteU64(result, 8, (ulong)fileListOffset);
        BinaryUtil.WriteU32(result, 16, (uint)(8 + listSize));
        result[20] = Flags;
        result[21] = Priority;
        byte[] md5;
        using (SaveTrace.Measure("package checksum"))
            md5 = Checksums.PackageMd5(diskOrder.Select(f => f.Uncompressed));
        md5.CopyTo(result, 22);
        BinaryUtil.WriteU16(result, 38, 1);
        return result;
    }

    internal static byte[] Decompress(string name, CompressionMethod method, byte[] compressed, uint uncompressedSize)
    {
        try
        {
            switch (method)
            {
                case CompressionMethod.None:
                    return compressed;
                case CompressionMethod.Zlib:
                {
                    using var input = new MemoryStream(compressed);
                    using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream();
                    zlib.CopyTo(output);
                    return output.ToArray();
                }
                case CompressionMethod.Zstd:
                {
                    using var decompressor = new Decompressor();
                    return decompressor.Unwrap(compressed, (int)uncompressedSize).ToArray();
                }
                default:
                    throw new SaveFormatException($"'{name}' uses a compression method this editor does not support.");
            }
        }
        catch (SaveFormatException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SaveFormatException($"Could not unpack '{name}' from the save.", ex);
        }
    }

    private static byte[] Compress(string name, CompressionMethod method, byte[] uncompressed, byte flags)
    {
        _ = flags;
        switch (method)
        {
            case CompressionMethod.None:
                return uncompressed;
            case CompressionMethod.Zstd:
            {
                using (SaveTrace.Measure("zstd compress"))
                using (var compressor = new Compressor(3))
                    return compressor.Wrap(uncompressed).ToArray();
            }
            default:
                throw new SaveFormatException($"Cannot rewrite '{name}' with its original compression.");
        }
    }
}

public sealed class PackageIndexEntry
{
    public required string Name { get; init; }
    public required CompressionMethod Method { get; init; }
    public required byte Flags { get; init; }
    public required long Offset { get; init; }
    public required uint SizeOnDisk { get; init; }
    public required uint UncompressedSize { get; init; }
}

/// <summary>
/// File list of an .lsv package. Individual files can be unpacked without
/// reading the rest of the save.
/// </summary>
public sealed class PackageIndex
{
    public required string Path { get; init; }
    public List<PackageIndexEntry> Files { get; } = new();

    public bool UsesZlib => Files.Any(f => f.Method == CompressionMethod.Zlib);
    public bool HasZstd => Files.Any(f => f.Method == CompressionMethod.Zstd);

    public static PackageIndex Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length < LspkPackage.HeaderLength)
            throw new SaveFormatException("This file is not a Baldur's Gate 3 save package.");

        var header = new byte[LspkPackage.HeaderLength];
        stream.ReadExactly(header);
        if (header[0] != (byte)'L' || header[1] != (byte)'S' || header[2] != (byte)'P' || header[3] != (byte)'K')
            throw new SaveFormatException("This file is not a Baldur's Gate 3 save package.");

        uint version = BinaryUtil.U32(header, 4);
        if (version != LspkPackage.Version)
            throw new SaveFormatException($"This save uses package version {version}, which this editor does not support.");

        ulong fileListOffset = BinaryUtil.U64(header, 8);
        uint fileListSize = BinaryUtil.U32(header, 16);
        if (fileListOffset + fileListSize > (ulong)stream.Length || fileListSize < 8)
            throw new SaveFormatException("The save's file list is damaged.");

        stream.Position = (long)fileListOffset;
        var list = new byte[fileListSize];
        stream.ReadExactly(list);
        uint count = BinaryUtil.U32(list, 0);
        uint compressedSize = BinaryUtil.U32(list, 4);
        if (8 + compressedSize > fileListSize)
            throw new SaveFormatException("The save's file list is damaged.");

        var entries = new byte[checked((int)count * 272)];
        int decoded = LZ4Codec.Decode(list.AsSpan(8, (int)compressedSize), entries);
        if (decoded != entries.Length)
            throw new SaveFormatException("The save's file list could not be read.");

        var index = new PackageIndex { Path = path };
        for (int i = 0; i < count; i++)
        {
            var entry = entries.AsSpan(i * 272, 272);
            string name = BinaryUtil.ReadCString(entry.Slice(0, 256));
            ulong offset = BinaryUtil.U32(entry, 256) | ((ulong)BinaryUtil.U16(entry, 260) << 32);
            byte flags = entry[263];
            uint sizeOnDisk = BinaryUtil.U32(entry, 264);
            uint uncompressedSize = BinaryUtil.U32(entry, 268);
            if (offset + sizeOnDisk > (ulong)stream.Length)
                throw new SaveFormatException($"The save file '{name}' is damaged.");

            index.Files.Add(new PackageIndexEntry
            {
                Name = name,
                Method = (CompressionMethod)(flags & 0x0f),
                Flags = flags,
                Offset = (long)offset,
                SizeOnDisk = sizeOnDisk,
                UncompressedSize = uncompressedSize
            });
        }

        return index;
    }

    public byte[]? ReadFile(string name)
    {
        var file = Files.FirstOrDefault(f => f.Name == name);
        if (file == null) return null;

        using var stream = File.OpenRead(Path);
        stream.Position = file.Offset;
        var compressed = new byte[file.SizeOnDisk];
        stream.ReadExactly(compressed);
        return LspkPackage.Decompress(file.Name, file.Method, compressed, file.UncompressedSize);
    }
}

public sealed class SaveFormatException : Exception
{
    public SaveFormatException(string message) : base(message) { }
    public SaveFormatException(string message, Exception inner) : base(message, inner) { }
}
