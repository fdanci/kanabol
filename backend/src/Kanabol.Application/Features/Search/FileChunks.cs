namespace Kanabol.Application.Features.Search;

/// <summary>
/// A file's text in chunks, each with a vector of its own (SPEC section 26.4): a whole document doesn't fit in a
/// vector that still means something. A chunk has at most Size characters and ends where a paragraph does, else
/// where a sentence does, else between two words, never in the first half of its room; the next one starts about
/// Overlap characters before that end, at the start of a word, so a sentence at the edge is whole in at least one.
/// </summary>
public static class FileChunks
{
    /// <summary>The most characters a chunk has, and what is cut from a found one before it goes to the chat model.</summary>
    public const int Size = 500;

    /// <summary>About what two neighbouring chunks have in common.</summary>
    public const int Overlap = 100;

    private const string SentenceEnds = ".!?…";

    /// <summary>The chunks of a text, in order; none for one with only white space.</summary>
    public static IReadOnlyList<string> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var chunks = new List<string>();
        var start = SkipWhiteSpace(text, 0);
        while (start < text.Length)
        {
            if (text.Length - start <= Size)
            {
                Add(chunks, text[start..]);
                break;
            }

            var end = End(text, start);
            Add(chunks, text[start..end]);
            start = NextStart(text, start, end);
        }

        return chunks;
    }

    private static void Add(List<string> chunks, string chunk)
    {
        var trimmed = chunk.Trim();
        if (trimmed.Length > 0)
        {
            chunks.Add(trimmed);
        }
    }

    /// <summary>
    /// Where the chunk from start ends: at the last paragraph break in the second half of its room, else after the
    /// last sentence's end there, else at the last white space there, else at the room's end, inside a long word.
    /// </summary>
    private static int End(string text, int start)
    {
        var room = start + Size;
        var least = start + (Size / 2);

        var paragraph = text.LastIndexOf("\n\n", room - 1, room - least, StringComparison.Ordinal);
        if (paragraph > least)
        {
            return paragraph;
        }

        for (var i = room - 1; i > least; i--)
        {
            if (char.IsWhiteSpace(text[i]) && SentenceEnds.Contains(text[i - 1], StringComparison.Ordinal))
            {
                return i;
            }
        }

        for (var i = room - 1; i > least; i--)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                return i;
            }
        }

        return room;
    }

    /// <summary>
    /// The first word that starts at least Overlap characters before the end, after the chunk's own start; the
    /// end itself when there's none, inside a long word.
    /// </summary>
    private static int NextStart(string text, int start, int end)
    {
        var next = Math.Max(end - Overlap, start + 1);
        while (next < end && !char.IsWhiteSpace(text[next - 1]))
        {
            next++;
        }

        next = SkipWhiteSpace(text, next);
        return next < end ? next : SkipWhiteSpace(text, end);
    }

    private static int SkipWhiteSpace(string text, int from)
    {
        while (from < text.Length && char.IsWhiteSpace(text[from]))
        {
            from++;
        }

        return from;
    }
}
