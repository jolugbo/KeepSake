using System.IO.Compression;

namespace KeepSake.API.Services;

/// <summary>Identifies uploads by their first bytes instead of trusting the file name.</summary>
public static class UploadedFileType
{
    public static async Task<string?> DetectAsync(IFormFile file, bool allowPdf, CancellationToken cancellationToken)
    {
        var header = new byte[12];
        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAtLeastAsync(header, header.Length, false, cancellationToken);
        if (read >= 3 && header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff) return ".jpg";
        if (read >= 8 && header.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (read >= 12 && header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8)) return ".webp";
        if (allowPdf && read >= 5 && header.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) return ".pdf";
        return null;
    }

    /// <summary>
    /// True for a Word document (.docx): a zip package with Word's main part and no macros. Only the list of parts is read,
    /// nothing is unpacked.
    /// </summary>
    public static bool IsWordDocument(Stream stream)
    {
        // The shortest possible zip file has 22 bytes. ZipArchive fails in its own way on anything shorter.
        if (stream.Length < 22) return false;
        try
        {
            using var package = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var parts = package.Entries.Select(entry => entry.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return parts.Contains("[Content_Types].xml") && parts.Contains("word/document.xml") &&
                !parts.Any(part => part.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidDataException) { return false; }
    }

    public static string ContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" => "image/jpeg", ".png" => "image/png", ".webp" => "image/webp", ".pdf" => "application/pdf",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => "application/octet-stream"
    };
}
