using System.Text.RegularExpressions;

namespace Kanabol.Application.Features.Chat;

/// <summary>
/// The pieces of an answer as the asker gets them while it flows (SPEC section 28.6): the names put back in place of
/// the aliases, as ChatAliases.Show puts them in the whole text. An alias such as Om-12 can come cut between two
/// pieces, so the end of a piece that may be the start of one waits for the next piece, or for Flush. Each piece is
/// shown with the one character before it, which tells an alias from the end of a longer word as in the whole text,
/// so the pieces given add up to Show of everything added.
/// </summary>
public sealed partial class AnswerPieces(ChatAliases aliases)
{
    private string _waiting = "";
    private char? _before;

    /// <summary>The next piece as the model wrote it; gives what of it may go now, maybe nothing.</summary>
    public string Add(string piece)
    {
        _waiting += piece;
        return Give(_waiting.Length - MayBeAnAlias().Match(_waiting).Length);
    }

    /// <summary>What waited, now that no piece follows.</summary>
    public string Flush() => Give(_waiting.Length);

    /// <summary>Starts again, as when the text so far wasn't the answer.</summary>
    public void Clear()
    {
        _waiting = "";
        _before = null;
    }

    private string Give(int ready)
    {
        if (ready == 0)
        {
            return "";
        }

        var going = _waiting[..ready];
        // The character before can't be part of an alias, or it would have waited: Show leaves it as it is.
        var shown = _before is { } before ? aliases.Show(before + going)[1..] : aliases.Show(going);
        _before = going[^1];
        _waiting = _waiting[ready..];
        return shown;
    }

    // The end of a text that may be the start of an alias, as ChatAliases writes it or sets apart what a person wrote.
    [GeneratedRegex(@"O(?:m(?:[-‑]\d*)?)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex MayBeAnAlias();
}
