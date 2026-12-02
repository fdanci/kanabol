using System.Text.Json.Serialization;

namespace Kanabol.Application.Features.Chat;

/// <summary>The step of the cost calculator's periods (SPEC section 23.4): calendar months, or days.</summary>
public enum ChatCostStep
{
    Month,
    Day,
}

/// <summary>
/// What the calls to the models cost (SPEC section 23.4), from From to To, both included, on the work schedule's
/// clock, whose zone is TimeZone. Total is the whole span, and Periods cut it by month or by day, each one there
/// even without calls, in order. Only models' calls, tokens and dollars: no text, and no person.
/// </summary>
public sealed record ChatCostsDto(
    DateOnly From,
    DateOnly To,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChatCostStep>))] ChatCostStep By,
    string TimeZone,
    ChatCostPeriodDto Total,
    IReadOnlyList<ChatCostPeriodDto> Periods);

/// <summary>
/// One period, its first and last day included: the chat's calls apart from the embedding model's, and those apart
/// by what they vectorized, a search's question or the tasks. CostUsd and CallsWithoutCost are the three together.
/// </summary>
public sealed record ChatCostPeriodDto(
    DateOnly From,
    DateOnly To,
    ChatModelCallsDto Chat,
    EmbeddingModelCallsDto Search,
    EmbeddingModelCallsDto Vectorization,
    decimal CostUsd,
    int CallsWithoutCost);

/// <summary>
/// The chat model's calls, with the tokens read apart from those written, which cost more. CostUsd adds up the calls
/// that have a cost; CallsWithoutCost counts those from before the prices, whose tokens are counted without money.
/// </summary>
public sealed record ChatModelCallsDto(int Calls, long InputTokens, long OutputTokens, decimal CostUsd, int CallsWithoutCost);

/// <summary>The embedding model's calls of one purpose; the cost as for the chat's.</summary>
public sealed record EmbeddingModelCallsDto(int Calls, long Tokens, decimal CostUsd, int CallsWithoutCost);
