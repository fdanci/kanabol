namespace Kanabol.Application.Abstractions;

/// <summary>
/// The calls to the models added up per period in SQL (SPEC section 23.4): the rows of chat_calls and embedding_calls,
/// counted by the period they fall in. The periods are given by their starts, in order, and the end of the last; a
/// call outside them isn't counted. The rows hold no text and no person, so neither does what comes out.
/// </summary>
public interface ICallTotals
{
    Task<IReadOnlyList<PeriodCalls>> SumAsync(IReadOnlyList<DateTimeOffset> starts, DateTimeOffset end, CancellationToken ct);
}

/// <summary>What a model was called for: the chat, a search's question, or the tasks' vectorization.</summary>
public enum CallKind
{
    Chat,
    Search,
    Vectorization,
}

/// <summary>
/// The calls of one kind in one period, by its index among the starts; a period without calls of the kind has no
/// row. An embedding model only reads, so its tokens are InputTokens and OutputTokens is 0. CostUsd adds up the calls
/// that have a cost; CallsWithoutCost counts those written before the prices, whose tokens count without money.
/// </summary>
public sealed record PeriodCalls(
    int Period,
    CallKind Kind,
    int Calls,
    long InputTokens,
    long OutputTokens,
    decimal CostUsd,
    int CallsWithoutCost);
