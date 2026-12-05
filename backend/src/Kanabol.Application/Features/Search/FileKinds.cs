namespace Kanabol.Application.Features.Search;

/// <summary>
/// The files whose text goes into the search (SPEC section 26.4, decided 2026-12-05), by the extension of their
/// name, whatever its case: txt, md, pdf and docx. Images, scanned PDFs, tables (csv, xlsx) and zip stay out.
/// </summary>
public static class FileKinds
{
    public const string Txt = ".txt";

    public const string Md = ".md";

    public const string Pdf = ".pdf";

    public const string Docx = ".docx";

    public static IReadOnlyList<string> Read { get; } = [Txt, Md, Pdf, Docx];

    /// <summary>The kind of a file's name, as in Read, or null for one whose text isn't read.</summary>
    public static string? Of(string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return Read.Contains(extension) ? extension : null;
    }
}
