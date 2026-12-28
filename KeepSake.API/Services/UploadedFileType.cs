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

    public static string ContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" => "image/jpeg", ".png" => "image/png", ".webp" => "image/webp", ".pdf" => "application/pdf",
        _ => "application/octet-stream"
    };
}
