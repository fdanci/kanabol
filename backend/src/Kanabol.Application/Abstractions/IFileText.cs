using Kanabol.Domain.Search;

namespace Kanabol.Application.Abstractions;

/// <summary>
/// The text of an attached file, for the search by meaning (SPEC section 26.4): txt and md as UTF-8, docx from its
/// word/document.xml, pdf from its pages. The implementation is in Infrastructure, so Application knows no PDF
/// package. A file is untrusted: the reading has a time limit and a size limit, and one that breaks either, or
/// doesn't open, is Unreadable, never an exception.
/// </summary>
public interface IFileText
{
    /// <summary>
    /// At most maxCharacters of the text of a file of one of the kinds FileKinds reads, told apart by fileName's
    /// extension. IsCut says the file had more.
    /// </summary>
    Task<TextOfFile> ReadAsync(Stream content, string fileName, int maxCharacters, CancellationToken ct);
}

/// <summary>
/// What came out of a file: its text with Read, nothing with NoText or Unreadable. Problem says why a file is
/// Unreadable, in words of ours, never with anything of the file, so it can go in a log.
/// </summary>
public sealed record TextOfFile(AttachmentTextState State, string Text, bool IsCut, string? Problem = null)
{
    public static TextOfFile NoText { get; } = new(AttachmentTextState.NoText, "", false);

    public static TextOfFile Read(string text, bool isCut) => new(AttachmentTextState.Read, text, isCut);

    public static TextOfFile Unreadable(string problem) => new(AttachmentTextState.Unreadable, "", false, problem);
}
