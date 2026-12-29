using System.IO.Compression;
using System.Text;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace KeepSake.Tests;

/// <summary>Builds small PDFs and pictures in memory, so the tests need no sample files.</summary>
internal static class TestFiles
{
    public const double TrimWidthPt = 8.25 * 72;
    public const double TrimHeightPt = 11.85 * 72;
    public const double BleedPt = 1 / 25.4 * 72;

    /// <summary>A PDF with the given page sizes (in points). Each page carries one RGB photo of the given pixel size, shown at the given inches wide.</summary>
    public static byte[] RgbPdf(IEnumerable<(double Width, double Height)> pages, int photoPixels = 300, double photoInches = 1)
    {
        var builder = new PdfDocumentBuilder();
        var png = Png(photoPixels, photoPixels, 2);
        foreach (var (width, height) in pages)
        {
            var page = builder.AddPage(width, height);
            var size = photoInches * 72;
            page.AddPng(png, new PdfRectangle(10, 10, 10 + size, 10 + size));
        }
        return builder.Build();
    }

    public static byte[] TrimPages(int count, int photoPixels = 300, double photoInches = 1) =>
        RgbPdf(Enumerable.Repeat((TrimWidthPt, TrimHeightPt), count), photoPixels, photoInches);

    /// <summary>A one page PDF whose only photo is a 300 x 300 pixel DeviceCMYK image shown 1 inch wide.</summary>
    public static byte[] CmykPdf()
    {
        var pixels = new byte[300 * 300 * 4];
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, true)) zlib.Write(pixels);
        var imageData = packed.ToArray();
        var content = Encoding.ASCII.GetBytes("q 72 0 0 72 10 10 cm /Im1 Do Q");

        using var file = new MemoryStream();
        var offsets = new List<long>();
        void Write(string text) => file.Write(Encoding.ASCII.GetBytes(text));
        void Object(int number, string body) { offsets.Add(file.Position); Write($"{number} 0 obj\n{body}\nendobj\n"); }
        Write("%PDF-1.4\n");
        Object(1, "<< /Type /Catalog /Pages 2 0 R >>");
        Object(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Object(3, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {TrimWidthPt:0.###} {TrimHeightPt:0.###}] /Resources << /XObject << /Im1 5 0 R >> >> /Contents 4 0 R >>");
        offsets.Add(file.Position);
        Write($"4 0 obj\n<< /Length {content.Length} >>\nstream\n");
        file.Write(content);
        Write("\nendstream\nendobj\n");
        offsets.Add(file.Position);
        Write($"5 0 obj\n<< /Type /XObject /Subtype /Image /Width 300 /Height 300 /ColorSpace /DeviceCMYK /BitsPerComponent 8 /Filter /FlateDecode /Length {imageData.Length} >>\nstream\n");
        file.Write(imageData);
        Write("\nendstream\nendobj\n");
        var xref = file.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return file.ToArray();
    }

    /// <summary>A plain PNG of one colour. colourType 2 is RGB and 0 is grey.</summary>
    public static byte[] Png(int width, int height, int colourType)
    {
        var channels = colourType == 2 ? 3 : 1;
        var row = new byte[1 + width * channels];
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, true))
            for (var y = 0; y < height; y++) zlib.Write(row);

        using var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; header[9] = (byte)colourType;
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        stream.Write(length);
        var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        stream.Write(body);
        var crc = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(body));
        stream.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}
