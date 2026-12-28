using System.IO.Compression;
using System.Text;
using Bg3Editor.Core;
using K4os.Compression.LZ4;
using ZstdSharp;

namespace Bg3Editor.Tests;

internal static class SyntheticSave
{
    public static string Write(string folder, bool zlib, string fileName = "Synthetic.lsv")
    {
        Directory.CreateDirectory(folder);
        var globals = BuildGlobals();
        var saveInfo = Encoding.UTF8.GetBytes("""
            {
              "Active Party": { "Characters": [ { "Origin": "Generic", "Level": 2, "Experience Points (Total)": 300 } ] },
              "Game Version": "VERSION",
              "Save Name": "Synthetic"
            }
            """.Replace("VERSION", zlib ? "4.1.1.6020829" : "4.1.1.7209685"));

        var files = new List<(string Name, byte[] Data)>
        {
            ("Globals.lsf", globals),
            ("SaveInfo.json", saveInfo)
        };
        var path = Path.Combine(folder, fileName);
        File.WriteAllBytes(path, Pack(files, zlib));
        return path;
    }

    private static byte[] BuildGlobals()
    {
        var blob = BuildNewAge();
        return BuildLsf(blob);
    }

    private static byte[] BuildNewAge()
    {
        // One character. Ability points live in a 28-byte array: unused, then STR..CHA.
        var name = Encoding.UTF8.GetBytes("Hero\0");
        var tables = new (string Name, int Row, int Rows)[]
        {
            ("core.v0.Level", 32, 1),
            ("core.v0.EntityId", 16, 1),
            ("game.experience.v0.ExperienceComponent", 12, 1),
            ("game.stats.v0.LevelComponent", 4, 1),
            ("game.experience.v0.AvailableLevelComponent", 4, 1),
            ("game.stats.v3.StatsComponent", 36, 1),
            ("game.character_creation.v1.CharacterCreationStatsComponent", 88, 1)
        };

        int cursor = 8;
        var starts = new int[tables.Length];
        for (int i = 0; i < tables.Length; i++)
        {
            starts[i] = cursor;
            cursor += tables[i].Row * tables[i].Rows;
        }
        int ownerStart = cursor;
        var ownerOffsets = new int[tables.Length];
        for (int i = 0; i < tables.Length; i++)
        {
            ownerOffsets[i] = cursor;
            cursor += 4 * tables[i].Rows;
        }
        int ownerEnd = cursor;
        int pointsAt = cursor;
        cursor += 28;
        int nameAt = cursor;
        cursor += name.Length;
        int dataSize = cursor;

        var data = new byte[dataSize];
        // Level row: entity list, owner map
        WriteU64(data, starts[0], (ulong)starts[1]);
        WriteU64(data, starts[0] + 8, (ulong)(starts[1] + 16));
        WriteU64(data, starts[0] + 16, (ulong)ownerStart); // placeholder, replaced with map later
        WriteU64(data, starts[0] + 24, (ulong)ownerEnd);

        var entity = LarianGuid.Parse("11111111-2222-3333-4444-555555555555");
        entity.Bytes.CopyTo(data, starts[1]);

        WriteU32(data, starts[2], 300);
        WriteU32(data, starts[2] + 4, 300);
        WriteU32(data, starts[3], 2);
        WriteU32(data, starts[4], 2);
        int[] scores = { 15, 14, 13, 12, 10, 8 };
        for (int i = 0; i < 6; i++) WriteU32(data, starts[5] + 8 + i * 4, (uint)scores[i]);

        // creation row
        WriteU64(data, starts[6] + 56, (ulong)nameAt);
        WriteU32(data, starts[6] + 64, (uint)name.Length);
        WriteU64(data, starts[6] + 72, (ulong)pointsAt);
        WriteU64(data, starts[6] + 80, (ulong)(pointsAt + 28));
        int[] points = { 0, 7, 6, 5, 4, 2, 0 };
        for (int i = 0; i < 7; i++) WriteU32(data, pointsAt + i * 4, (uint)points[i]);
        name.CopyTo(data, nameAt);

        for (int i = 0; i < tables.Length; i++)
            WriteU32(data, ownerOffsets[i], 0);

        // Owner map sits after the data we already placed? The level row currently points
        // map at ownerStart, but owner lists occupy ownerStart..ownerEnd. Put the map after data
        // by extending the data section.
        int mapAt = dataSize;
        int mapSize = tables.Length * 32;
        var grown = new byte[dataSize + mapSize];
        data.CopyTo(grown, 0);
        WriteU64(grown, starts[0] + 16, (ulong)mapAt);
        WriteU64(grown, starts[0] + 24, (ulong)(mapAt + mapSize));
        for (int i = 0; i < tables.Length; i++)
        {
            int at = mapAt + i * 32;
            WriteU64(grown, at, (ulong)ownerOffsets[i]);
            WriteU64(grown, at + 8, (ulong)(ownerOffsets[i] + 4 * tables[i].Rows));
            WriteU64(grown, at + 16, (ulong)i);
            WriteU64(grown, at + 24, (ulong)tables[i].Rows);
        }
        data = grown;
        dataSize = grown.Length;

        var names = new MemoryStream();
        var nameOffsets = new int[tables.Length];
        for (int i = 0; i < tables.Length; i++)
        {
            nameOffsets[i] = (int)names.Length;
            var bytes = Encoding.UTF8.GetBytes(tables[i].Name);
            names.Write(bytes);
        }
        var nameBlob = names.ToArray();
        var records = new byte[tables.Length * 48];
        for (int i = 0; i < tables.Length; i++)
        {
            int at = i * 48;
            WriteU64(records, at, (ulong)nameOffsets[i]);
            WriteU32(records, at + 8, (uint)Encoding.UTF8.GetByteCount(tables[i].Name));
            WriteU32(records, at + 24, (uint)tables[i].Row);
            WriteU64(records, at + 32, (ulong)tables[i].Rows);
            WriteU64(records, at + 40, (ulong)starts[i]);
        }

        var blob = new byte[48 + data.Length + nameBlob.Length + records.Length];
        blob[0] = (byte)'L'; blob[1] = (byte)'S'; blob[2] = (byte)'M'; blob[3] = (byte)'F';
        blob[4] = 1; blob[5] = 1; blob[6] = 0; blob[7] = 8;
        WriteU64(blob, 16, (ulong)data.Length);
        WriteU64(blob, 24, (ulong)(nameBlob.Length + records.Length));
        WriteU32(blob, 32, (uint)nameBlob.Length);
        WriteU16(blob, 36, (ushort)tables.Length);
        WriteU16(blob, 38, 32);
        data.CopyTo(blob, 48);
        nameBlob.CopyTo(blob, 48 + data.Length);
        records.CopyTo(blob, 48 + data.Length + nameBlob.Length);
        WriteU64(blob, 8, Checksums.NewAge(blob.AsSpan(48)));
        return blob;
    }

    private static byte[] BuildLsf(byte[] newAge)
    {
        var names = BuildNameTable(new[] { "NewAge" });
        var nodes = new byte[12];
        WriteU32(nodes, 0, 0); // name index 0
        WriteI32(nodes, 4, 0); // first attribute
        WriteI32(nodes, 8, -1);

        var attrs = new byte[12];
        WriteU32(attrs, 0, 0);
        uint info = 25u | ((uint)newAge.Length << 6);
        WriteU32(attrs, 4, info);
        WriteI32(attrs, 8, 0);

        var stringsC = Lz4Block(names);
        var nodesC = Lz4Frame(nodes);
        var attrsC = Lz4Frame(attrs);
        var valuesC = Lz4Frame(newAge);
        var keysC = Array.Empty<byte>();

        var file = new byte[64 + stringsC.Length + nodesC.Length + attrsC.Length + valuesC.Length];
        file[0] = (byte)'L'; file[1] = (byte)'S'; file[2] = (byte)'O'; file[3] = (byte)'F';
        WriteU32(file, 4, 7);
        WriteU32(file, 16, (uint)names.Length); WriteU32(file, 20, (uint)stringsC.Length);
        WriteU32(file, 24, 0); WriteU32(file, 28, 0);
        WriteU32(file, 32, (uint)nodes.Length); WriteU32(file, 36, (uint)nodesC.Length);
        WriteU32(file, 40, (uint)attrs.Length); WriteU32(file, 44, (uint)attrsC.Length);
        WriteU32(file, 48, (uint)newAge.Length); WriteU32(file, 52, (uint)valuesC.Length);
        file[56] = 0x22;
        int pos = 64;
        stringsC.CopyTo(file, pos); pos += stringsC.Length;
        nodesC.CopyTo(file, pos); pos += nodesC.Length;
        attrsC.CopyTo(file, pos); pos += attrsC.Length;
        valuesC.CopyTo(file, pos);
        _ = keysC;
        return file;
    }

    private static byte[] BuildNameTable(string[] names)
    {
        using var ms = new MemoryStream();
        WriteU32(ms, 1);
        WriteU16(ms, (ushort)names.Length);
        foreach (var name in names)
        {
            var bytes = Encoding.UTF8.GetBytes(name);
            WriteU16(ms, (ushort)bytes.Length);
            ms.Write(bytes);
        }
        return ms.ToArray();
    }

    private static byte[] Pack(List<(string Name, byte[] Data)> files, bool zlib)
    {
        using var output = new MemoryStream();
        output.Write(new byte[40]);
        var placed = new List<(string Name, long Offset, byte[] Compressed, byte Flags)>();
        foreach (var file in files)
        {
            byte[] compressed = zlib ? Zlib(file.Data) : Zstd(file.Data);
            byte flags = zlib ? (byte)0x21 : (byte)0x23;
            long offset = output.Position;
            output.Write(compressed);
            placed.Add((file.Name, offset, compressed, flags));
            long relative = output.Position - 40;
            int pad = (int)((64 - (relative % 64)) % 64);
            for (int i = 0; i < pad; i++) output.WriteByte(0xAD);
        }

        long listOffset = output.Position;
        var entries = new byte[files.Count * 272];
        for (int i = 0; i < placed.Count; i++)
        {
            var name = Encoding.UTF8.GetBytes(placed[i].Name);
            name.CopyTo(entries, i * 272);
            WriteU32(entries, i * 272 + 256, (uint)placed[i].Offset);
            entries[i * 272 + 263] = placed[i].Flags;
            WriteU32(entries, i * 272 + 264, (uint)placed[i].Compressed.Length);
            WriteU32(entries, i * 272 + 268, (uint)files[i].Data.Length);
        }
        var compressedList = new byte[LZ4Codec.MaximumOutputSize(entries.Length)];
        int listSize = LZ4Codec.Encode(entries, compressedList);
        WriteU32(output, (uint)files.Count);
        WriteU32(output, (uint)listSize);
        output.Write(compressedList, 0, listSize);

        var result = output.ToArray();
        result[0] = (byte)'L'; result[1] = (byte)'S'; result[2] = (byte)'P'; result[3] = (byte)'K';
        WriteU32(result, 4, 18);
        WriteU64(result, 8, (ulong)listOffset);
        WriteU32(result, 16, (uint)(8 + listSize));
        var md5 = Checksums.PackageMd5(files.Select(f => f.Data));
        md5.CopyTo(result, 22);
        result[38] = 1;
        return result;
    }

    private static byte[] Zstd(byte[] data)
    {
        using var compressor = new Compressor(3);
        return compressor.Wrap(data).ToArray();
    }

    private static byte[] Zlib(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(data);
        return output.ToArray();
    }

    private static byte[] Lz4Block(byte[] data)
    {
        var target = new byte[LZ4Codec.MaximumOutputSize(data.Length)];
        int n = LZ4Codec.Encode(data, target);
        return target.AsSpan(0, n).ToArray();
    }

    private static byte[] Lz4Frame(byte[] data)
    {
        using var output = new MemoryStream();
        using (var encoder = K4os.Compression.LZ4.Streams.LZ4Stream.Encode(output, leaveOpen: true))
            encoder.Write(data);
        return output.ToArray();
    }

    private static void WriteU16(byte[] data, int offset, ushort value) =>
        BitConverter.TryWriteBytes(data.AsSpan(offset, 2), value);
    private static void WriteU32(byte[] data, int offset, uint value) =>
        BitConverter.TryWriteBytes(data.AsSpan(offset, 4), value);
    private static void WriteI32(byte[] data, int offset, int value) =>
        BitConverter.TryWriteBytes(data.AsSpan(offset, 4), value);
    private static void WriteU64(byte[] data, int offset, ulong value) =>
        BitConverter.TryWriteBytes(data.AsSpan(offset, 8), value);
    private static void WriteU32(Stream stream, uint value)
    {
        Span<byte> b = stackalloc byte[4];
        BitConverter.TryWriteBytes(b, value);
        stream.Write(b);
    }
    private static void WriteU16(Stream stream, ushort value)
    {
        Span<byte> b = stackalloc byte[2];
        BitConverter.TryWriteBytes(b, value);
        stream.Write(b);
    }
}
