using System.Text.RegularExpressions;
using Kanabol.Domain.Common;

namespace Kanabol.Domain.Chat;

/// <summary>
/// A conversation of the chat (SPEC section 23.1): questions saved together, of the person who started it, who
/// alone sees, continues and deletes it, the Admin included. Each question still goes to the model alone. It starts
/// with its first question, which gives it its title, and goes away whole, with its questions, when deleted; the
/// calls to the models stay, since they hold no text.
/// </summary>
public sealed partial class ChatConversation : Entity
{
    /// <summary>A title is the start of the first question, enough to tell conversations apart in a list.</summary>
    public const int MaxTitleLength = 80;

    private readonly List<ChatQuestion> _questions = [];

    public ChatConversation(Guid userId, ChatQuestion first)
    {
        ArgumentNullException.ThrowIfNull(first);

        UserId = userId;
        Title = TitleOf(first.Question);
        StartedAt = first.AskedAt;
        Add(first);
    }

    private ChatConversation()
    {
    }

    public Guid UserId { get; private set; }

    public string Title { get; private set; } = null!;

    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>When its last question was asked: the list shows the latest first.</summary>
    public DateTimeOffset LastAskedAt { get; private set; }

    /// <summary>In the order they were asked.</summary>
    public IReadOnlyList<ChatQuestion> Questions => _questions;

    /// <summary>A further question; whether the caller is its owner is the handler's to check.</summary>
    public void Add(ChatQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);

        _questions.Add(question);
        if (question.AskedAt > LastAskedAt)
        {
            LastAskedAt = question.AskedAt;
        }
    }

    /// <summary>
    /// The question on one line, its spaces and new lines as single spaces. A longer one is cut at the last whole
    /// word that fits, or at the length when one word is longer, and ends with an ellipsis.
    /// </summary>
    public static string TitleOf(string question)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);

        var line = Spaces().Replace(question, " ").Trim();
        if (line.Length <= MaxTitleLength)
        {
            return line;
        }

        var room = MaxTitleLength - 1;
        var cut = line.LastIndexOf(' ', room);
        var start = cut > 0 ? line[..cut] : line[..room];
        return start.TrimEnd() + "…";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
