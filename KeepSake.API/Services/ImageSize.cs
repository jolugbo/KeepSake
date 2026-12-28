using System.Buffers.Binary;

namespace KeepSake.API.Services;

/// <summary>Reads the pixel size of a JPEG, PNG or WebP from its header, without decoding the picture.</summary>
public static class ImageSize
{
    public static async Task<(int Width, int Height)?> ReadAsync(Stream stream, string extension, CancellationToken token)
    {
        try
        {
            return extension switch
            {
                ".png" => await PngAsync(stream, token),
                ".webp" => await WebpAsync(stream, token),
                ".jpg" => await JpegAsync(stream, token),
                _ => null
            };
        }
        catch (EndOfStreamException) { return null; }
    }

    private static async Task<(int, int)?> PngAsync(Stream stream, CancellationToken token)
    {
        var header = await TakeAsync(stream, 24, token);
        return Valid(BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20)));
    }

    private static async Task<(int, int)?> WebpAsync(Stream stream, CancellationToken token)
    {
        var h = await TakeAsync(stream, 30, token);
        if (h.AsSpan(12, 4).SequenceEqual("VP8X"u8))
            return Valid(1 + (h[24] | h[25] << 8 | h[26] << 16), 1 + (h[27] | h[28] << 8 | h[29] << 16));
        if (h.AsSpan(12, 4).SequenceEqual("VP8L"u8))
        {
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(21));
            return Valid((int)(bits & 0x3fff) + 1, (int)(bits >> 14 & 0x3fff) + 1);
        }
        return h.AsSpan(12, 4).SequenceEqual("VP8 "u8)
            ? Valid(BinaryPrimitives.ReadUInt16LittleEndian(h.AsSpan(26)) & 0x3fff, BinaryPrimitives.ReadUInt16LittleEndian(h.AsSpan(28)) & 0x3fff)
            : null;
    }

    private static async Task<(int, int)?> JpegAsync(Stream stream, CancellationToken token)
    {
        await TakeAsync(stream, 2, token);
        while (true)
        {
            var marker = await TakeAsync(stream, 2, token);
            if (marker[0] != 0xff) return null;
            while (marker[1] == 0xff) marker[1] = (await TakeAsync(stream, 1, token))[0];
            if (marker[1] is 0xd9 or 0xda) return null;
            var length = BinaryPrimitives.ReadUInt16BigEndian(await TakeAsync(stream, 2, token)) - 2;
            if (length < 0) return null;
            // The frame header (SOF) carries the size. C4, C8 and CC share the range but are other segments.
            if (marker[1] is >= 0xc0 and <= 0xcf and not (0xc4 or 0xc8 or 0xcc))
            {
                var frame = await TakeAsync(stream, 5, token);
                return Valid(BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(3)), BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(1)));
            }
            await TakeAsync(stream, length, token);
        }
    }

    private static (int, int)? Valid(int width, int height) => width > 0 && height > 0 ? (width, height) : null;

    private static async Task<byte[]> TakeAsync(Stream stream, int count, CancellationToken token)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer, token);
        return buffer;
    }
}
