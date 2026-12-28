using K4os.Compression.LZ4.Streams;

namespace Native;

/// <summary>
/// LSLib's package reader asks for one LZ4 frame when a package is solid.
/// The native LSLib library is not shipped, so the frame is decoded in managed code.
/// </summary>
internal static class LZ4FrameCompressor
{
    public static byte[] Decompress(byte[] frame)
    {
        try
        {
            using var input = new MemoryStream(frame, writable: false);
            using var decoder = LZ4Stream.Decode(input, leaveOpen: true);
            using var output = new MemoryStream();
            decoder.CopyTo(output);
            if (output.Length == 0)
                throw new InvalidDataException("A solid game package decompressed to an empty frame.");
            return output.ToArray();
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException("A solid game package could not be decompressed. " + ex.Message, ex);
        }
    }
}
