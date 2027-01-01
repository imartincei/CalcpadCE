using Calcpad.Core;
using Calcpad.Server.Services;

namespace Calcpad.Tests.Server;

public class DocumentExportTests
{
    [Fact]
    public void PdfSettings_MergeAcrossCommentsAndUseTheFileInfoTitle()
    {
        var settings = DocumentExport.GetPdfSettings("""
            '<!--{"pdf":{"format":"A4","marginTop":"1cm"}}-->
            a = 1
            '<!--{"pdf":{"marginTop":"2cm"}}-->
            '<!--{"fileInfo":{"title":"Beam"}}-->
            """, "fallback");
        Assert.Equal("A4", settings.Format);
        Assert.Equal("2cm", settings.MarginTop);
        Assert.Equal("Beam", settings.DocumentTitle);
        Assert.Equal("fallback", DocumentExport.GetPdfSettings("a = 1", "fallback").DocumentTitle);
    }

    [Fact]
    public void EmbedImages_InlinesLocalFilesOnly()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "a b.png"), [1, 2, 3]);
            const string untouched = """<img src="https://x.org/a.png"><img src="missing.png">""";
            Assert.Equal("""<img src="data:image/png;base64,AQID">""" + untouched,
                DocumentExport.EmbedImages("""<img src="a%20b.png">""" + untouched, dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Fragment_OmitsThePageTemplate()
    {
        var html = new CalcpadService().Convert("a = 1", new Settings(), debug: false, fragment: true).Html;
        Assert.DoesNotContain("<html", html);
        Assert.Contains("a", html);
    }

    [Theory]
    [InlineData("a == b", "a ≡ b")]
    [InlineData("a <= b && c", "a ≤ b ∧ c")]
    [InlineData("'x == y", "'x == y")]
    public void WorksheetReader_ReplacesOperatorsOutsideComments(string source, string expected) =>
        Assert.Equal(expected, WorksheetReader.Read(source));
}
