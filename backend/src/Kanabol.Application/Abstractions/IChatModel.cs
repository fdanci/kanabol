namespace Kanabol.Application.Abstractions;

/// <summary>
/// The chat models of one provider (SPEC sections 20.6 and 25.3). The Claude API in Infrastructure now, a fake one
/// in the tests: the rest of the code only knows this. Each request names the model it goes to, so one
/// implementation serves every model of Chat:Models. It keeps nothing between calls, so each request carries the
/// whole conversation; it runs no tool itself, it only asks, and the application runs them.
/// </summary>
public interface IChatModel
{
    /// <summary>
    /// One call: the model and its effort, the instructions, the conversation so far and the tools the model may ask
    /// for. Throws ChatFailedException when the model doesn't answer or refuses the call.
    /// </summary>
    Task<ChatReply> AskAsync(ChatRequest request, CancellationToken ct);

    /// <summary>
    /// The same call, read as the model writes it (SPEC section 28): each piece of the reply's text goes to the
    /// listener, in order, before the reply is whole; the thinking and the tool calls don't. Once listener.Stop is
    /// set, the call is closed where it got to and the reply ends as ChatEnd.Stopped. A failure, before the first
    /// piece or after some, is a ChatFailedException, as for AskAsync; only a failure before the first piece is tried
    /// once more.
    /// </summary>
    Task<ChatReply> StreamAsync(ChatRequest request, ChatListener listener, CancellationToken ct);
}

/// <summary>
/// Who reads a reply while the model writes it (SPEC section 28): Written gets each piece of its text, as the model
/// wrote it, aliases and all, and Stop ends the call early. Written is awaited before the next piece is read.
/// </summary>
public sealed record ChatListener(Func<string, ValueTask> Written, CancellationToken Stop);

/// <summary>
/// What one call sends. Model is the provider's id of the model asked, such as claude-sonnet-5-5, and Effort how much
/// it thinks before it answers, one of ChatModelOptions.Efforts, both from Chat:Models; every round of a question
/// goes to the same model. History is the conversation's earlier questions with their answers, oldest first, the same
/// at every round of a question and empty in a new conversation (SPEC section 26.7): the implementation puts it before
/// the messages. The messages start with the person's question; after a reply that asked for tools comes that reply,
/// as it came, and then one message with the result of every tool it asked for.
/// </summary>
public sealed record ChatRequest(
    string Model,
    string Effort,
    string Instructions,
    IReadOnlyList<ChatTurn> History,
    IReadOnlyList<ChatMessage> Messages,
    IReadOnlyList<ChatTool> Tools);

/// <summary>
/// An earlier question of the conversation and the text of its answer, as the person wrote and got them, with the
/// people's names already hidden: no search result, figure or source goes with them (SPEC section 26.7).
/// </summary>
public sealed record ChatTurn(string Question, string Answer);

/// <summary>
/// What the model wrote: a text, or the tools it asks for, and the tokens of the call, apart by their price (SPEC
/// section 23.3): InputTokens read at the input price, CacheWriteTokens read and written into the provider's prompt
/// cache, CacheReadTokens read from it, and OutputTokens written. The three read ones never overlap, and together they
/// are everything the model read; each implementation translates its provider into them, so a provider that counts
/// the cached tokens among the input ones gives InputTokens without them, and one that charges nothing to write to
/// its cache gives no CacheWriteTokens. Model is the one that answered, as the provider names it, which so far has been
/// the very id asked for; the price is the one of the model asked. ProviderContent is the reply as the provider wrote
/// it: the provider wants it back unchanged in the next call, so nothing else reads it and it never reaches a log.
/// </summary>
public sealed record ChatReply(
    ChatEnd End,
    string Text,
    IReadOnlyList<ChatToolCall> ToolCalls,
    string Model,
    int InputTokens,
    int OutputTokens,
    int CacheWriteTokens = 0,
    int CacheReadTokens = 0,
    string? ProviderContent = null)
{
    /// <summary>Everything the model read, whatever its price: the instructions, the tools and the conversation.</summary>
    public int ReadTokens => InputTokens + CacheWriteTokens + CacheReadTokens;
}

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

    /// <summary>
    /// The person stopped it while it was written (SPEC section 28): the text is what came until then, with no tool
    /// call. The provider gives the tokens written only at the end of a reply, so a stopped one carries a count made
    /// from its text.
    /// </summary>
    Stopped,
}
