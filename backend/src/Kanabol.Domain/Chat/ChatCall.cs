using Kanabol.Domain.Common;

namespace Kanabol.Domain.Chat;

/// <summary>
/// One call the chat model answered (SPEC section 20.7), with the tokens it read and the tokens it wrote, apart,
/// since they are priced apart, and the model that answered, which sets the price. Numbers only: no question, no
/// answer, nothing a person wrote.
/// </summary>
public sealed class ChatCall : Entity
{
    public ChatCall(string model, int inputTokens, int outputTokens, DateTimeOffset calledAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);

        Model = model;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        CalledAt = calledAt;
    }

    private ChatCall()
    {
    }

    public string Model { get; private set; } = null!;

    public int InputTokens { get; private set; }

    public int OutputTokens { get; private set; }

    public DateTimeOffset CalledAt { get; private set; }
}
