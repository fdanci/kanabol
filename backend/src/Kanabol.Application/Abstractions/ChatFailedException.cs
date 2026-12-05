namespace Kanabol.Application.Abstractions;

/// <summary>
/// The chat model didn't answer: it couldn't be reached, took too long, refused the call or answered something
/// that isn't a reply. The message says what happened, never the conversation or a key (SPEC section 20.7).
/// </summary>
public sealed class ChatFailedException : Exception
{
    public ChatFailedException()
    {
    }

    public ChatFailedException(string message)
        : base(message)
    {
    }

    public ChatFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
