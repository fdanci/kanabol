using Kanabol.Domain.Common;

namespace Kanabol.Domain.Chat;

/// <summary>
/// One call the chat model answered (SPEC section 20.7), with its tokens apart by price (section 23.3): those read at
/// the input price, those read and written into the provider's prompt cache, those read from it, and those written.
/// Also the model that answered and what the call cost. Numbers only: no question, no answer, nothing a person wrote.
/// </summary>
public sealed class ChatCall : Entity
{
    public ChatCall(
        string model,
        int inputTokens,
        int outputTokens,
        int cacheWriteTokens,
        int cacheReadTokens,
        decimal costUsd,
        DateTimeOffset calledAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(cacheWriteTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(cacheReadTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(costUsd);

        Model = model;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        CacheWriteTokens = cacheWriteTokens;
        CacheReadTokens = cacheReadTokens;
        CostUsd = costUsd;
        CalledAt = calledAt;
    }

    private ChatCall()
    {
    }

    public string Model { get; private set; } = null!;

    /// <summary>The tokens read at the input price: neither written into the prompt cache nor read from it.</summary>
    public int InputTokens { get; private set; }

    public int OutputTokens { get; private set; }

    /// <summary>
    /// The tokens read and written into the provider's prompt cache, at the price of a write. 0 on the rows written
    /// before the cache, when every token read was at the input price.
    /// </summary>
    public int CacheWriteTokens { get; private set; }

    /// <summary>The tokens read from the provider's prompt cache, at the price of a read. 0 on the rows written before the cache.</summary>
    public int CacheReadTokens { get; private set; }

    /// <summary>
    /// What the call cost in dollars, at the prices in the configuration when it was written, so a new price
    /// doesn't rewrite the past. Empty on the rows written before step 4, when there were no prices.
    /// </summary>
    public decimal? CostUsd { get; private set; }

    public DateTimeOffset CalledAt { get; private set; }
}
