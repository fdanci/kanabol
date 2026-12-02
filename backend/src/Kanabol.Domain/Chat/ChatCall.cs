using Kanabol.Domain.Common;

namespace Kanabol.Domain.Chat;

/// <summary>
/// One call the chat model answered (SPEC section 20.7), with the tokens it read and the tokens it wrote, apart,
/// since they are priced apart, the model that answered and what the call cost (section 23.3). Numbers only: no
/// question, no answer, nothing a person wrote.
/// </summary>
public sealed class ChatCall : Entity
{
    public ChatCall(string model, int inputTokens, int outputTokens, decimal costUsd, DateTimeOffset calledAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(costUsd);

        Model = model;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        CostUsd = costUsd;
        CalledAt = calledAt;
    }

    private ChatCall()
    {
    }

    public string Model { get; private set; } = null!;

    public int InputTokens { get; private set; }

    public int OutputTokens { get; private set; }

    /// <summary>
    /// What the call cost in dollars, at the prices in the configuration when it was written, so a new price
    /// doesn't rewrite the past. Empty on the rows written before step 4, when there were no prices.
    /// </summary>
    public decimal? CostUsd { get; private set; }

    public DateTimeOffset CalledAt { get; private set; }
}
