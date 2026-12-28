using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Bg3Editor.Core;

/// <summary>
/// Checksums the game stores in Patch 8 saves. Both were checked against public
/// Patch 8 sample saves: the package header value and every NewAge blob matched.
/// </summary>
public static class Checksums
{
    public const ulong NewAgeSeed = 0xf0015eed5eedf001UL;

    /// <summary>
    /// LSPK v18 header checksum: MD5 of every file's uncompressed bytes, in the
    /// order those files sit on disk, then each digest byte plus one.
    /// </summary>
    public static byte[] PackageMd5(IEnumerable<byte[]> uncompressedFilesInDiskOrder)
    {
        using var md5 = MD5.Create();
        foreach (var file in uncompressedFilesInDiskOrder)
        {
            md5.TransformBlock(file, 0, file.Length, null, 0);
        }
        md5.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        var hash = md5.Hash ?? throw new InvalidOperationException("MD5 produced no hash.");
        for (int i = 0; i < hash.Length; i++)
        {
            hash[i] = (byte)(hash[i] + 1);
        }
        return hash;
    }

    /// <summary>
    /// NewAge checksum: first half of MurmurHash3 x64_128 over everything after
    /// the 48-byte header, with both state halves seeded with 0xf0015eed5eedf001.
    /// </summary>
    public static ulong NewAge(ReadOnlySpan<byte> blobAfterHeader) =>
        MurmurHash3X64_128(blobAfterHeader, NewAgeSeed).H1;

    public static (ulong H1, ulong H2) MurmurHash3X64_128(ReadOnlySpan<byte> data, ulong seed)
    {
        const ulong c1 = 0x87c37b91114253d5UL;
        const ulong c2 = 0x4cf5ad432745937fUL;

        ulong h1 = seed;
        ulong h2 = seed;
        int blockCount = data.Length / 16;
        for (int i = 0; i < blockCount; i++)
        {
            var block = data.Slice(i * 16, 16);
            ulong k1 = BinaryPrimitives.ReadUInt64LittleEndian(block);
            ulong k2 = BinaryPrimitives.ReadUInt64LittleEndian(block.Slice(8));

            k1 *= c1;
            k1 = RotateLeft(k1, 31);
            k1 *= c2;
            h1 ^= k1;
            h1 = RotateLeft(h1, 27);
            h1 += h2;
            h1 = h1 * 5 + 0x52dce729UL;

            k2 *= c2;
            k2 = RotateLeft(k2, 33);
            k2 *= c1;
            h2 ^= k2;
            h2 = RotateLeft(h2, 31);
            h2 += h1;
            h2 = h2 * 5 + 0x38495ab5UL;
        }

        var tail = data.Slice(blockCount * 16);
        ulong t1 = 0;
        ulong t2 = 0;
        for (int i = 0; i < tail.Length; i++)
        {
            if (i < 8) t1 |= (ulong)tail[i] << (8 * i);
            else t2 |= (ulong)tail[i] << (8 * (i - 8));
        }
        if (tail.Length > 8)
        {
            t2 *= c2;
            t2 = RotateLeft(t2, 33);
            t2 *= c1;
            h2 ^= t2;
        }
        if (tail.Length > 0)
        {
            t1 *= c1;
            t1 = RotateLeft(t1, 31);
            t1 *= c2;
            h1 ^= t1;
        }

        h1 ^= (ulong)data.Length;
        h2 ^= (ulong)data.Length;
        h1 += h2;
        h2 += h1;
        h1 = Fmix(h1);
        h2 = Fmix(h2);
        h1 += h2;
        h2 += h1;
        return (h1, h2);
    }

    private static ulong RotateLeft(ulong value, int bits) =>
        (value << bits) | (value >> (64 - bits));

    private static ulong Fmix(ulong value)
    {
        value ^= value >> 33;
        value *= 0xff51afd7ed558ccdUL;
        value ^= value >> 33;
        value *= 0xc4ceb9fe1a85ec53UL;
        value ^= value >> 33;
        return value;
    }
}
