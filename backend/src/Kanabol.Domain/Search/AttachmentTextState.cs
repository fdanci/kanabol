namespace Kanabol.Domain.Search;

/// <summary>What came of reading a file for the search, stored as text (SPEC section 26.5).</summary>
public enum AttachmentTextState
{
    /// <summary>Its text was read, in chunks.</summary>
    Read,

    /// <summary>It opened, with no text in it, as a scanned PDF.</summary>
    NoText,

    /// <summary>It didn't open, or went past a limit of the reading.</summary>
    Unreadable,
}
