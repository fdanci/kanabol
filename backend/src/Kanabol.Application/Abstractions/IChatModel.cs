namespace Kanabol.Application.Abstractions;

/// <summary>
/// A model that answers in text or asks for tools (SPEC section 20.6). The Claude API in Infrastructure now, a
/// fake one in the tests: the rest of the code only knows this. It keeps nothing between calls, so each request
/// carries the whole conversation; it runs no tool itself, it only asks, and the application runs them.
/// </summary>
public interface IChatModel
{
    /// <summary>The id of the model that is asked, such as claude-opus-5-5, from Chat:Model.</summary>
    string Name { get; }

    /// <summary>
    /// One call: the instructions, the conversation so far and the tools the model may ask for. Throws
    /// ChatFailedException when the model doesn't answer or refuses the call.
    /// </summary>
    Task<ChatReply> AskAsync(ChatRequest request, CancellationToken ct);
}

/// <summary>
/// What one call sends. The messages start with the person's question; after a reply that asked for tools comes
/// that reply, as it came, and then one message with the result of every tool it asked for.
/// </summary>
public sealed record ChatRequest(string Instructions, IReadOnlyList<ChatMessage> Messages, IReadOnlyList<ChatTool> Tools);

/// <summary>
/// What the model wrote: a text, or the tools it asks for, and the tokens of the call, the ones read apart from
/// the ones written, since they are priced apart. Model is the one that answered, which sets the price.
/// ProviderContent is the reply as the provider wrote it: the provider wants it back unchanged in the next call,
/// so nothing else reads it and it never reaches a log.
/// </summary>
public sealed record ChatReply(
    ChatEnd End,
    string Text,
    IReadOnlyList<ChatToolCall> ToolCalls,
    string Model,
    int InputTokens,
    int OutputTokens,
    string? ProviderContent = null);

/// <summary>Why the model stopped writing.</summary>
public enum ChatEnd
{
    /// <summary>The answer is whole.</summary>
    Answered,

    /// <summary>It waits for the results of the tools it asked for.</summary>
    AskedForTools,

    /// <summary>It reached Chat:MaxAnswerTokens before finishing, so the text is only a part.</summary>
    CutShort,

    /// <summary>The provider declined the request.</summary>
    Refused,
}
