using System.IO.Compression;
using System.Text;
using KeepSake.API.Services;

namespace KeepSake.Tests;

/// <summary>Which uploads count as a Word document.</summary>
public sealed class WordDocumentTests
{
    private static MemoryStream Package(params string[] parts)
    {
        var stream = new MemoryStream();
        using (var package = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var part in parts) package.CreateEntry(part);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void A_docx_package_is_accepted() =>
        Assert.True(UploadedFileType.IsWordDocument(Package("[Content_Types].xml", "word/document.xml")));

    [Fact]
    public void Macros_and_other_packages_are_refused()
    {
        Assert.False(UploadedFileType.IsWordDocument(Package("[Content_Types].xml", "word/document.xml", "word/vbaProject.bin")));
        Assert.False(UploadedFileType.IsWordDocument(Package("[Content_Types].xml", "xl/workbook.xml")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a word file")]
    [InlineData("This text is longer than the smallest zip file, but it is still only text.")]
    public void Files_that_are_not_packages_are_refused(string content) =>
        Assert.False(UploadedFileType.IsWordDocument(new MemoryStream(Encoding.UTF8.GetBytes(content))));
}
