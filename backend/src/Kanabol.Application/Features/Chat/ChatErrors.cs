using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Chat;

public static class ChatErrors
{
    /// <summary>With Chat:Enabled false there is no chat model to ask (SPEC section 20.6).</summary>
    public static readonly Error TurnedOff = Error.Conflict("Chat.TurnedOff", "The chat is off: Chat:Enabled is false.");

    /// <summary>The chat model didn't answer, so there is no answer (SPEC section 20.6).</summary>
    public static readonly Error ModelFailed = Error.Unavailable(
        "Chat.ModelFailed",
        "The chat model didn't answer. Try again in a moment.");

    /// <summary>
    /// No conversation of the asker's has this id (SPEC section 23.1). Someone else's gets the same, so it can't
    /// tell that one exists.
    /// </summary>
    public static readonly Error ConversationNotFound = Error.NotFound("Chat.ConversationNotFound", "This conversation doesn't exist.");
}
