using System.IO.Compression;
using System.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Kanabol.Application.Tests.Features.Search;

/// <summary>Files made in the test, of the kinds whose text goes into the search (SPEC section 26.11).</summary>
internal static class TestFiles
{
    private const string WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>A docx with only what is read of one: word/document.xml, or the entry given, with the body given.</summary>
    public static byte[] Docx(string body, string entry = "word/document.xml")
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
            writer.Write($"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="{WordNamespace}"><w:body>{body}</w:body></w:document>""");
        }

        return file.ToArray();
    }

    /// <summary>A docx of one paragraph for each text given.</summary>
    public static byte[] DocxOf(params string[] paragraphs) =>
        Docx(string.Concat(paragraphs.Select(paragraph => $"<w:p><w:r><w:t>{paragraph}</w:t></w:r></w:p>")));

    /// <summary>
    /// A pdf with a page for each text given, in Helvetica, whose letters have no diacritics; an empty text is a page
    /// without any, as a scan.
    /// </summary>
    public static byte[] Pdf(params string[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in pages)
        {
            var page = builder.AddPage(PageSize.A4);
            if (text.Length > 0)
            {
                page.AddText(text, 12, new PdfPoint(50, 700), font);
            }
        }

        return builder.Build();
    }
}
