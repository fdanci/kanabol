using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Chat;

public static class ChatErrors
{
    /// <summary>With Chat:Enabled false there is no chat model to ask (SPEC section 20.6).</summary>
    public static readonly Error TurnedOff = Error.Conflict("Chat.TurnedOff", "The chat is off: Chat:Enabled is false.");

    /// <summary>
    /// This month's calls to the models cost as much as Chat:MonthlyLimitUsd or more, so the chat stops until the next
    /// month (SPEC section 23.5). The message gives no amount: the money is only for chat.costs (section 23.2).
    /// </summary>
    public static readonly Error MonthlyLimitReached = Error.Conflict(
        "Chat.MonthlyLimitReached",
        "The chat is stopped until next month: this month's calls to the models reached the monthly limit.");

    /// <summary>The chat model didn't answer, so there is no answer (SPEC section 20.6).</summary>
    public static readonly Error ModelFailed = Error.Unavailable(
        "Chat.ModelFailed",
        "The chat model didn't answer. Try again in a moment.");

    /// <summary>
    /// No conversation of the asker's has this id (SPEC section 23.1). Someone else's gets the same, so it can't
    /// tell that one exists.
    /// </summary>
    public static readonly Error ConversationNotFound = Error.NotFound("Chat.ConversationNotFound", "This conversation doesn't exist.");

    /// <summary>
    /// No answer of the asker's is flowing with this id (SPEC section 28.3): it ended, or it never was. Someone else's
    /// gets the same.
    /// </summary>
    public static readonly Error AnswerNotFound = Error.NotFound("Chat.AnswerNotFound", "No answer of yours is flowing with this id.");
}
