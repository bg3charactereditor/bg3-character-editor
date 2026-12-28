namespace Bg3Editor.Core;

/// <summary>
/// Larian stores a GUID with the first three groups little-endian and each
/// later pair of bytes swapped.
/// </summary>
public readonly struct LarianGuid : IEquatable<LarianGuid>
{
    public byte[] Bytes { get; }

    public LarianGuid(byte[] bytes)
    {
        if (bytes.Length != 16) throw new ArgumentException("A GUID is 16 bytes.", nameof(bytes));
        Bytes = bytes;
    }

    public static LarianGuid Parse(string text)
    {
        var hex = text.Replace("-", "", StringComparison.Ordinal);
        if (hex.Length != 32) throw new FormatException("Not a GUID: " + text);
        var raw = Convert.FromHexString(hex);
        var stored = new byte[16];
        stored[0] = raw[3]; stored[1] = raw[2]; stored[2] = raw[1]; stored[3] = raw[0];
        stored[4] = raw[5]; stored[5] = raw[4];
        stored[6] = raw[7]; stored[7] = raw[6];
        stored[8] = raw[9]; stored[9] = raw[8];
        stored[10] = raw[11]; stored[11] = raw[10];
        stored[12] = raw[13]; stored[13] = raw[12];
        stored[14] = raw[15]; stored[15] = raw[14];
        return new LarianGuid(stored);
    }

    public string ToText()
    {
        var b = Bytes;
        return string.Create(36, b, static (span, b) =>
        {
            WriteHex(span, 0, b[3]); WriteHex(span, 2, b[2]); WriteHex(span, 4, b[1]); WriteHex(span, 6, b[0]);
            span[8] = '-';
            WriteHex(span, 9, b[5]); WriteHex(span, 11, b[4]);
            span[13] = '-';
            WriteHex(span, 14, b[7]); WriteHex(span, 16, b[6]);
            span[18] = '-';
            WriteHex(span, 19, b[9]); WriteHex(span, 21, b[8]);
            span[23] = '-';
            WriteHex(span, 24, b[11]); WriteHex(span, 26, b[10]);
            WriteHex(span, 28, b[13]); WriteHex(span, 30, b[12]);
            WriteHex(span, 32, b[15]); WriteHex(span, 34, b[14]);
        });
    }

    public bool Equals(LarianGuid other) => Bytes.AsSpan().SequenceEqual(other.Bytes);
    public override bool Equals(object? obj) => obj is LarianGuid other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var b in Bytes) hash.Add(b);
        return hash.ToHashCode();
    }
    public override string ToString() => ToText();

    private static void WriteHex(Span<char> span, int offset, byte value)
    {
        const string digits = "0123456789abcdef";
        span[offset] = digits[value >> 4];
        span[offset + 1] = digits[value & 0x0f];
    }
}
