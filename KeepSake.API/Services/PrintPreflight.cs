using System.Text.Json;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Graphics.Colors;

namespace KeepSake.API.Services;

public enum PreflightLevel { Error, Warning, Info }

public sealed record PreflightFinding(PreflightLevel Level, string Message, int? Page = null);

/// <summary>What the check found. A file passes when it has no errors; warnings are for a person to read.</summary>
public sealed record PreflightReport(bool Passed, string FileType, int? PageCount, IReadOnlyList<PreflightFinding> Findings);

/// <summary>
/// Checks a customer-approved proof against the printer's specification before the file is sent to print:
/// A4 portrait trim of 8.25 x 11.85 inches with 1 mm bleed, CMYK, and enough resolution.
/// It only reads the file. It never changes it, so colours are never converted behind anyone's back.
/// </summary>
public static class PrintPreflight
{
    public const double TrimWidthMm = 8.25 * 25.4;
    public const double TrimHeightMm = 11.85 * 25.4;
    public const double BleedMm = 1;
    /// <summary>How far a page may be from the trim size, or the trim size plus bleed, and still count as that size.</summary>
    public const double ToleranceMm = 0.5;
    public const int GoodDpi = 300;
    public const int MinimumDpi = 150;
    private const double MmPerPoint = 25.4 / 72;
    private const int MaxListedPages = 5;

    public static async Task<PreflightReport> CheckAsync(Stream file, string extension, int? expectedPages, CancellationToken token)
    {
        var findings = new List<PreflightFinding>();
        int? pages = null;
        try
        {
            if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer, token);
                buffer.Position = 0;
                pages = CheckPdf(buffer, expectedPages, findings);
            }
            else
            {
                pages = 1;
                await CheckImageAsync(file, extension.ToLowerInvariant(), expectedPages, findings, token);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            findings.Add(new(PreflightLevel.Error, "The file could not be read. It may be damaged or password protected. Ask the designer to export it again."));
        }
        return new PreflightReport(findings.All(finding => finding.Level != PreflightLevel.Error),
            extension.TrimStart('.').ToUpperInvariant(), pages, findings);
    }

    /// <summary>The number of pages bought, read from an order item's saved options.</summary>
    public static int? PageCountFromOptions(string? optionsJson)
    {
        if (string.IsNullOrWhiteSpace(optionsJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(optionsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var option in document.RootElement.EnumerateArray())
                if (option.ValueKind == JsonValueKind.Object &&
                    option.TryGetProperty("pageCount", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var pages))
                    return pages;
        }
        catch (JsonException) { }
        return null;
    }

    private static int CheckPdf(Stream pdf, int? expectedPages, List<PreflightFinding> findings)
    {
        using var document = PdfDocument.Open(pdf);
        var pageCount = document.NumberOfPages;
        if (pageCount == 0)
        {
            findings.Add(new(PreflightLevel.Error, "The PDF has no pages."));
            return 0;
        }
        if (expectedPages.HasValue && expectedPages.Value != pageCount)
            findings.Add(new(PreflightLevel.Warning,
                $"The PDF has {pageCount} pages, but the customer bought {expectedPages.Value}. If the cover is a separate file, this is fine; otherwise ask the designer to correct it."));

        var wrongSize = new List<int>();
        var rotated = new List<int>();
        var lowest = new Dictionary<int, double>();
        var rgb = new List<int>();
        var other = new List<int>();
        var hasImages = false;
        string? firstSizeProblem = null;

        foreach (var page in document.GetPages())
        {
            var widthMm = page.Width * MmPerPoint;
            var heightMm = page.Height * MmPerPoint;
            if (page.Rotation.Value != 0) rotated.Add(page.Number);
            if (!IsPrintSize(widthMm, heightMm))
            {
                wrongSize.Add(page.Number);
                firstSizeProblem ??= $"{widthMm:0.#} x {heightMm:0.#} mm";
            }

            foreach (var image in page.GetImages())
            {
                if (image.IsImageMask) continue;
                hasImages = true;
                var dpi = EffectiveDpi(image);
                if (dpi is { } value && (!lowest.TryGetValue(page.Number, out var known) || value < known)) lowest[page.Number] = value;
                switch (Kind(image.ColorSpaceDetails))
                {
                    case ColourKind.Rgb: rgb.Add(page.Number); break;
                    case ColourKind.Other: other.Add(page.Number); break;
                }
            }
        }

        if (wrongSize.Count > 0)
            findings.Add(new(PreflightLevel.Error,
                $"{Pages(wrongSize)} {(wrongSize.Count == 1 ? "is" : "are")} not the right size ({firstSizeProblem}" +
                $"{(wrongSize.Count > 1 ? " on the first" : "")}). Pages must be {TrimWidthMm:0.##} x {TrimHeightMm:0.##} mm (8.25 x 11.85 in) portrait, " +
                $"or {TrimWidthMm + 2 * BleedMm:0.##} x {TrimHeightMm + 2 * BleedMm:0.##} mm with {BleedMm:0} mm bleed."));
        if (rotated.Count > 0)
            findings.Add(new(PreflightLevel.Warning, $"{Pages(rotated)} {(rotated.Count == 1 ? "is" : "are")} rotated. Check the page sits upright when printed."));

        var veryLow = lowest.Where(pair => pair.Value < MinimumDpi).Select(pair => pair.Key).OrderBy(n => n).ToList();
        var low = lowest.Where(pair => pair.Value >= MinimumDpi && pair.Value < GoodDpi).Select(pair => pair.Key).OrderBy(n => n).ToList();
        if (veryLow.Count > 0)
            findings.Add(new(PreflightLevel.Error,
                $"Photos on {Pages(veryLow)} are below {MinimumDpi} dpi at their printed size (lowest {lowest.Where(pair => veryLow.Contains(pair.Key)).Min(pair => pair.Value):0} dpi). They will look blurry. Use larger photos or print them smaller."));
        if (low.Count > 0)
            findings.Add(new(PreflightLevel.Warning,
                $"Photos on {Pages(low)} are between {MinimumDpi} and {GoodDpi} dpi at their printed size. {GoodDpi} dpi or more is recommended."));
        if (rgb.Count > 0)
            findings.Add(new(PreflightLevel.Warning,
                $"Photos on {Pages(rgb.Distinct().ToList())} are RGB. The printer prints in CMYK, so colours will be converted and may look duller. Ask the printer whether they convert RGB files or want CMYK."));
        if (other.Count > 0)
            findings.Add(new(PreflightLevel.Info, $"Photos on {Pages(other.Distinct().ToList())} use a special colour setup (such as spot colours). Check with the printer."));
        if (!hasImages)
            findings.Add(new(PreflightLevel.Info, "The PDF has no photos."));
        findings.Add(new(PreflightLevel.Info,
            "Not checked: fonts, and the colours of text and shapes. Open the PDF once in a viewer before it goes to the printer."));
        return pageCount;
    }

    private static async Task CheckImageAsync(Stream file, string extension, int? expectedPages, List<PreflightFinding> findings, CancellationToken token)
    {
        var size = await ImageSize.ReadAsync(file, extension, token);
        if (size is null)
        {
            findings.Add(new(PreflightLevel.Error, "The picture's size could not be read."));
            return;
        }
        var (width, height) = size.Value;
        if (expectedPages is > 1)
            findings.Add(new(PreflightLevel.Error,
                $"This is a single picture, but the order needs {expectedPages.Value} pages. Ask the designer for one PDF with every page."));
        var ratio = (double)width / height;
        var trimRatio = TrimWidthMm / TrimHeightMm;
        var bleedRatio = (TrimWidthMm + 2 * BleedMm) / (TrimHeightMm + 2 * BleedMm);
        var closest = Math.Min(Math.Abs(ratio / trimRatio - 1), Math.Abs(ratio / bleedRatio - 1));
        if (closest > 0.01)
            findings.Add(new(PreflightLevel.Error,
                $"The picture is {width} x {height} pixels, which is not the shape of an A4 portrait page (8.25 x 11.85 in). It would have to be cropped or stretched."));
        var dpi = width / (TrimWidthMm / 25.4);
        if (dpi < MinimumDpi)
            findings.Add(new(PreflightLevel.Error, $"At the printed size the picture is only {dpi:0} dpi. It will look blurry."));
        else if (dpi < GoodDpi)
            findings.Add(new(PreflightLevel.Warning, $"At the printed size the picture is {dpi:0} dpi. {GoodDpi} dpi or more is recommended."));
        findings.Add(new(PreflightLevel.Warning,
            "JPEG, PNG and WebP files are RGB. The printer prints in CMYK, so colours will be converted and may look duller. A PDF is preferred."));
    }

    private static bool IsPrintSize(double widthMm, double heightMm) =>
        Near(widthMm, heightMm, TrimWidthMm, TrimHeightMm) || Near(widthMm, heightMm, TrimWidthMm + 2 * BleedMm, TrimHeightMm + 2 * BleedMm);

    private static bool Near(double width, double height, double wantedWidth, double wantedHeight) =>
        Math.Abs(width - wantedWidth) <= ToleranceMm && Math.Abs(height - wantedHeight) <= ToleranceMm;

    /// <summary>The photo's pixels divided by the inches it covers on the page, taking the lower of width and height.</summary>
    private static double? EffectiveDpi(IPdfImage image)
    {
        var widthInches = image.BoundingBox.Width / 72;
        var heightInches = image.BoundingBox.Height / 72;
        if (widthInches <= 0 || heightInches <= 0 || image.WidthInSamples <= 0 || image.HeightInSamples <= 0) return null;
        return Math.Min(image.WidthInSamples / widthInches, image.HeightInSamples / heightInches);
    }

    private enum ColourKind { Gray, Rgb, Cmyk, Other }

    private static ColourKind Kind(ColorSpaceDetails? details)
    {
        if (details is null) return ColourKind.Other;
        return details.BaseType switch
        {
            ColorSpace.DeviceGray or ColorSpace.CalGray => ColourKind.Gray,
            ColorSpace.DeviceRGB or ColorSpace.CalRGB => ColourKind.Rgb,
            ColorSpace.DeviceCMYK => ColourKind.Cmyk,
            ColorSpace.ICCBased => details.NumberOfColorComponents switch { 1 => ColourKind.Gray, 3 => ColourKind.Rgb, 4 => ColourKind.Cmyk, _ => ColourKind.Other },
            _ => ColourKind.Other
        };
    }

    private static string Pages(IReadOnlyList<int> numbers)
    {
        var listed = numbers.OrderBy(number => number).Take(MaxListedPages).ToArray();
        var text = string.Join(", ", listed);
        if (numbers.Count > listed.Length) text += $" and {numbers.Count - listed.Length} more";
        return numbers.Count == 1 ? $"Page {text}" : $"Pages {text}";
    }
}
