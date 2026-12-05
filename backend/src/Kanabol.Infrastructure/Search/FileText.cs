using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Search;
using Kanabol.Domain.Tasks;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Kanabol.Infrastructure.Search;

/// <summary>
/// The text of a txt, md, docx or pdf file (SPEC section 26.4): txt and md as UTF-8, docx from the paragraphs of its
/// word/document.xml, read with XmlReader, with no package, and pdf from its pages, in their content's order, with
/// PdfPig. A file is untrusted, so the reading has limits: the file is copied into memory up to Attachment.MaxSize,
/// a docx's word/document.xml may have at most MaxDocumentXmlBytes unzipped, and the whole reading has the time
/// limit given, after which the file is Unreadable. The reading itself runs on the thread pool and looks at the time
/// limit between pages, paragraphs and XML nodes; a single page that takes longer is left to end on its own, its
/// file already given up. Only the text's start is kept, up to the characters asked for.
/// </summary>
public sealed partial class FileText(TimeSpan timeLimit) : IFileText
{
    /// <summary>A broken or huge file can't hold the worker longer than this.</summary>
    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(30);

    /// <summary>A docx is a zip: its text, unzipped, may have at most this, so a small file can't fill the memory.</summary>
    public const long MaxDocumentXmlBytes = 50L * 1024 * 1024;

    private const string DocumentXml = "word/document.xml";

    private static readonly string[] _wordNamespaces =
    [
        "http://schemas.openxmlformats.org/wordprocessingml/2006/main",
        "http://purl.oclc.org/ooxml/wordprocessingml/main",
    ];

    public async Task<TextOfFile> ReadAsync(Stream content, string fileName, int maxCharacters, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCharacters);
        var kind = FileKinds.Of(fileName) ?? throw new ArgumentException("The file isn't of a kind whose text is read.", nameof(fileName));

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeLimit);
        try
        {
            var bytes = await Copy(content, limit.Token);
            var (text, isCut) = await Task.Run(() => Read(kind, bytes, maxCharacters, limit.Token), limit.Token).WaitAsync(limit.Token);
            text = Tidy(text);
            return text.Length == 0 ? TextOfFile.NoText : TextOfFile.Read(text, isCut);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return TextOfFile.Unreadable($"its reading took over {timeLimit.TotalSeconds:0} seconds");
        }
        catch (UnreadableFileException unreadable)
        {
            return TextOfFile.Unreadable(unreadable.Message);
        }
        catch (Exception exception)
        {
            // The type only: a parser's message can quote the file.
            return TextOfFile.Unreadable($"it doesn't open as a {kind[1..]} file ({exception.GetType().Name})");
        }
    }

    /// <summary>The file in memory, as a parser that seeks needs it, refused past the size an upload may have.</summary>
    private static async Task<byte[]> Copy(Stream content, CancellationToken ct)
    {
        using var copy = new MemoryStream();
        var buffer = new byte[81_920];
        int read;
        while ((read = await content.ReadAsync(buffer, ct)) > 0)
        {
            if (copy.Length + read > Attachment.MaxSize)
            {
                throw new UnreadableFileException($"it is over {Attachment.MaxSize / (1024 * 1024)} MB");
            }

            copy.Write(buffer, 0, read);
        }

        return copy.ToArray();
    }

    private static (string Text, bool IsCut) Read(string kind, byte[] bytes, int maxCharacters, CancellationToken ct) => kind switch
    {
        FileKinds.Pdf => Pdf(bytes, maxCharacters, ct),
        FileKinds.Docx => Docx(bytes, maxCharacters, ct),
        _ => Plain(bytes, maxCharacters),
    };

    /// <summary>UTF-8, or what its byte order mark says.</summary>
    private static (string Text, bool IsCut) Plain(byte[] bytes, int maxCharacters)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[maxCharacters + 1];
        var read = reader.ReadBlock(buffer, 0, buffer.Length);
        return read > maxCharacters ? (new string(buffer, 0, maxCharacters), true) : (new string(buffer, 0, read), false);
    }

    /// <summary>
    /// The text runs of the body, w:t, with w:tab and w:br, and an empty line after each paragraph, so the chunks can
    /// end with it. Deleted runs (w:delText) and field codes (w:instrText) aren't text the reader sees. No DTD and no
    /// resolver, so the XML can't reach anything else.
    /// </summary>
    private static (string Text, bool IsCut) Docx(byte[] bytes, int maxCharacters, CancellationToken ct)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var entry = zip.GetEntry(DocumentXml) ?? throw new UnreadableFileException($"it has no {DocumentXml}");
        if (entry.Length > MaxDocumentXmlBytes)
        {
            throw TooLarge();
        }

        using var xml = new CappedStream(entry.Open(), MaxDocumentXmlBytes, TooLarge);
        using var reader = XmlReader.Create(xml, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        });

        var text = new StringBuilder();
        var inText = false;
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            switch (reader.NodeType)
            {
                case XmlNodeType.Element when IsWord(reader):
                    switch (reader.LocalName)
                    {
                        case "t":
                            inText = !reader.IsEmptyElement;
                            break;
                        case "tab":
                            text.Append('\t');
                            break;
                        case "br" or "cr":
                            text.Append('\n');
                            break;
                    }

                    break;
                case XmlNodeType.EndElement when IsWord(reader):
                    if (reader.LocalName == "t")
                    {
                        inText = false;
                    }
                    else if (reader.LocalName == "p")
                    {
                        text.Append("\n\n");
                    }

                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace when inText:
                    text.Append(reader.Value);
                    break;
            }

            if (text.Length > maxCharacters)
            {
                return (text.ToString(0, maxCharacters), true);
            }
        }

        return (text.ToString(), false);
    }

    private static UnreadableFileException TooLarge() =>
        new($"its {DocumentXml} is over {MaxDocumentXmlBytes / (1024 * 1024)} MB unzipped");

    private static bool IsWord(XmlReader reader) => _wordNamespaces.Contains(reader.NamespaceURI);

    /// <summary>Page by page, in the order the content draws its text; a page without text, as a scan, adds nothing.</summary>
    private static (string Text, bool IsCut) Pdf(byte[] bytes, int maxCharacters, CancellationToken ct)
    {
        using var document = PdfDocument.Open(bytes);
        var text = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            text.Append(ContentOrderTextExtractor.GetText(page)).Append("\n\n");
            if (text.Length > maxCharacters)
            {
                return (text.ToString(0, maxCharacters), true);
            }
        }

        return (text.ToString(), false);
    }

    /// <summary>
    /// Line ends as \n, no control characters but \n and \t, no spaces at a line's end and at most one empty line in
    /// a row, so the chunks hold text, not layout.
    /// </summary>
    private static string Tidy(string text)
    {
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        text = ControlCharacters().Replace(text, "");
        text = SpacesBeforeALineEnd().Replace(text, "\n");
        text = EmptyLines().Replace(text, "\n\n");
        return text.Trim();
    }

    [GeneratedRegex(@"[\p{Cc}-[\n\t]]")]
    private static partial Regex ControlCharacters();

    [GeneratedRegex(@"[ \t ]+\n")]
    private static partial Regex SpacesBeforeALineEnd();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex EmptyLines();
}
