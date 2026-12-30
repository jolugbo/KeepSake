using KeepSake.API.Services;

namespace KeepSake.Tests;

public sealed class PrintPreflightTests
{
    private static Task<PreflightReport> Check(byte[] file, string extension = ".pdf", int? expectedPages = null) =>
        PrintPreflight.CheckAsync(new MemoryStream(file), extension, expectedPages, CancellationToken.None);

    private static bool Has(PreflightReport report, PreflightLevel level, string text) =>
        report.Findings.Any(finding => finding.Level == level && finding.Message.Contains(text, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public async Task Trim_size_pages_pass_and_the_page_count_is_read()
    {
        var report = await Check(TestFiles.TrimPages(4), expectedPages: 4);
        Assert.True(report.Passed);
        Assert.Equal(4, report.PageCount);
        Assert.DoesNotContain(report.Findings, finding => finding.Level == PreflightLevel.Error);
    }

    [Fact]
    public async Task Trim_size_plus_one_millimetre_bleed_also_passes()
    {
        var pages = Enumerable.Repeat((TestFiles.TrimWidthPt + 2 * TestFiles.BleedPt, TestFiles.TrimHeightPt + 2 * TestFiles.BleedPt), 2);
        var report = await Check(TestFiles.RgbPdf(pages));
        Assert.True(report.Passed);
    }

    [Fact]
    public async Task Plain_A4_is_rejected_because_the_printer_trim_is_a_little_taller()
    {
        var report = await Check(TestFiles.RgbPdf([(595.276, 841.89)]));
        Assert.False(report.Passed);
        Assert.True(Has(report, PreflightLevel.Error, "not the right size"));
    }

    [Fact]
    public async Task Landscape_pages_are_rejected()
    {
        var report = await Check(TestFiles.RgbPdf([(TestFiles.TrimHeightPt, TestFiles.TrimWidthPt)]));
        Assert.False(report.Passed);
    }

    [Fact]
    public async Task A_wrong_page_count_is_a_warning_not_an_error()
    {
        var report = await Check(TestFiles.TrimPages(3), expectedPages: 4);
        Assert.True(report.Passed);
        Assert.True(Has(report, PreflightLevel.Warning, "customer bought 4"));
    }

    [Fact]
    public async Task Photos_below_150_dpi_fail_and_between_150_and_300_warn()
    {
        // 300 pixels shown 3 inches wide is 100 dpi. Shown 1.5 inches wide it is 200 dpi.
        var blurry = await Check(TestFiles.TrimPages(1, 300, 3));
        Assert.False(blurry.Passed);
        Assert.True(Has(blurry, PreflightLevel.Error, "below 150 dpi"));

        var soft = await Check(TestFiles.TrimPages(1, 300, 1.5));
        Assert.True(soft.Passed);
        Assert.True(Has(soft, PreflightLevel.Warning, "recommended"));

        var sharp = await Check(TestFiles.TrimPages(1, 300, 1));
        Assert.False(Has(sharp, PreflightLevel.Warning, "recommended"));
    }

    [Fact]
    public async Task RGB_photos_are_flagged_and_CMYK_photos_are_not()
    {
        var rgb = await Check(TestFiles.TrimPages(1));
        Assert.True(Has(rgb, PreflightLevel.Warning, "RGB"));

        var cmyk = await Check(TestFiles.CmykPdf());
        Assert.True(cmyk.Passed);
        Assert.False(Has(cmyk, PreflightLevel.Warning, "RGB"));
        Assert.False(Has(cmyk, PreflightLevel.Warning, "dpi"));
        Assert.False(Has(cmyk, PreflightLevel.Info, "special colour"));
    }

    [Fact]
    public async Task A_file_that_is_not_a_PDF_gives_a_readable_error()
    {
        var report = await Check("this is not a pdf"u8.ToArray());
        Assert.False(report.Passed);
        Assert.True(Has(report, PreflightLevel.Error, "could not be read"));
    }

    [Fact]
    public async Task A_picture_with_the_right_shape_and_enough_pixels_passes_with_an_RGB_warning()
    {
        var report = await Check(TestFiles.Png(2475, 3555, 2), ".png", expectedPages: 1);
        Assert.True(report.Passed);
        Assert.True(Has(report, PreflightLevel.Warning, "RGB"));
    }

    [Fact]
    public async Task A_picture_with_the_wrong_shape_or_too_few_pixels_fails()
    {
        var square = await Check(TestFiles.Png(2000, 2000, 2), ".png");
        Assert.True(Has(square, PreflightLevel.Error, "not the shape"));

        var small = await Check(TestFiles.Png(800, 1148, 2), ".png");
        Assert.True(Has(small, PreflightLevel.Error, "blurry"));
    }

    [Fact]
    public async Task A_single_picture_cannot_be_a_multi_page_book()
    {
        var report = await Check(TestFiles.Png(2475, 3555, 2), ".png", expectedPages: 24);
        Assert.False(report.Passed);
        Assert.True(Has(report, PreflightLevel.Error, "needs 24 pages"));
    }

    [Theory]
    [InlineData("""[{"key":"24","name":"24 pages","pageCount":24,"unitPrice":50000}]""", 24)]
    [InlineData("""[{"key":"confirmed","pageCount":null}]""", null)]
    [InlineData("not json", null)]
    [InlineData(null, null)]
    public void The_bought_page_count_is_read_from_the_order_item_options(string? json, int? expected) =>
        Assert.Equal(expected, PrintPreflight.PageCountFromOptions(json));
}
