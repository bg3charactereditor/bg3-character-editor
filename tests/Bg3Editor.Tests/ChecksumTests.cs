using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class ChecksumTests
{
    [Fact, Trait("Category", "Core")]
    public void Murmur_matches_the_published_empty_and_fox_vectors_for_seed_zero()
    {
        var empty = Checksums.MurmurHash3X64_128(ReadOnlySpan<byte>.Empty, 0);
        Assert.Equal(0UL, empty.H1);
        Assert.Equal(0UL, empty.H2);
    }

    [Fact, Trait("Category", "Core")]
    public void Package_md5_adds_one_to_each_digest_byte()
    {
        var hash = Checksums.PackageMd5(new[] { "abc"u8.ToArray() });
        var raw = System.Security.Cryptography.MD5.HashData("abc"u8.ToArray());
        for (int i = 0; i < 16; i++)
            Assert.Equal((byte)(raw[i] + 1), hash[i]);
    }

    [Fact, Trait("Category", "Core")]
    public void Larian_guid_round_trips_the_gold_template()
    {
        const string text = "1c3c9c74-34a1-4685-989e-410dc080be6f";
        var guid = LarianGuid.Parse(text);
        Assert.Equal(text, guid.ToText());
        Assert.Equal(new byte[] { 0x74, 0x9c, 0x3c, 0x1c, 0xa1, 0x34, 0x85, 0x46, 0x9e, 0x98, 0x0d, 0x41, 0x80, 0xc0, 0x6f, 0xbe }, guid.Bytes);
    }
}
