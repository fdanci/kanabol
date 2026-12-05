namespace Kanabol.Application.Abstractions;

/// <summary>
/// The calls to the models added up per period in SQL (SPEC section 23.4): the rows of chat_calls and embedding_calls,
/// counted by the period they fall in. The periods are given by their starts, in order, and the end of the last; a
/// call outside them isn't counted. The rows hold no text and no person, so neither does what comes out.
/// </summary>
public interface ICallTotals
{
    Task<IReadOnlyList<PeriodCalls>> SumAsync(IReadOnlyList<DateTimeOffset> starts, DateTimeOffset end, CancellationToken ct);

    /// <summary>
    /// The chat's calls from From to before Until added up by the model on their rows, the name the provider gave
    /// (SPEC section 25.6); a model without calls in the span has no row.
    /// </summary>
    Task<IReadOnlyList<ModelCalls>> SumByModelAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken ct);
}

/// <summary>The chat's calls of one model, with their tokens apart by price and their cost, as in PeriodCalls.</summary>
public sealed record ModelCalls(
    string Model,
    int Calls,
    long InputTokens,
    long OutputTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    decimal CostUsd,
    int CallsWithoutCost);

/// <summary>What a model was called for: the chat, a search's question, or the tasks' vectorization.</summary>
public enum CallKind
{
    Chat,
    Search,
    Vectorization,
}

/// <summary>
/// The calls of one kind in one period, by its index among the starts; a period without calls of the kind has no
/// row. The tokens are apart by price, as on the rows (SPEC section 23.3): InputTokens read at the input price,
/// OutputTokens written, CacheWriteTokens written into the chat model's prompt cache and CacheReadTokens read from it.
/// An embedding model only reads and has no cache, so its tokens are InputTokens and the other three are 0. CostUsd
/// adds up the calls that have a cost; CallsWithoutCost counts those written before the prices, whose tokens count
/// without money.
/// </summary>
public sealed record PeriodCalls(
    int Period,
    CallKind Kind,
    int Calls,
    long InputTokens,
    long OutputTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    decimal CostUsd,
    int CallsWithoutCost);
