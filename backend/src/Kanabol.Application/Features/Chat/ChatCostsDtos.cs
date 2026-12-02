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
/// even without calls, in order. CurrentMonth is this month against the monthly limit, whatever the period asked for.
/// Only models' calls, tokens and dollars: no text, and no person.
/// </summary>
public sealed record ChatCostsDto(
    DateOnly From,
    DateOnly To,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChatCostStep>))] ChatCostStep By,
    string TimeZone,
    ChatCostPeriodDto Total,
    IReadOnlyList<ChatCostPeriodDto> Periods,
    ChatCostMonthDto CurrentMonth);

/// <summary>
/// The current calendar month on the work schedule's clock, from its first day to its last, against the monthly
/// limit (SPEC section 23.5). CostUsd is what the month's calls with a cost add up to, the chat's and the embedding
/// model's. LimitUsd is Chat:MonthlyLimitUsd, null when it isn't set, as it may not be with the chat off. Reached
/// says the chat refuses questions until the next month: the cost is the limit or more.
/// </summary>
public sealed record ChatCostMonthDto(DateOnly From, DateOnly To, decimal CostUsd, decimal? LimitUsd, bool Reached);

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
/// The chat model's calls, with their tokens apart by price, as the provider bills them (SPEC section 23.3):
/// InputTokens read at the input price, OutputTokens written, which cost more, CacheWriteTokens written into the
/// prompt cache and CacheReadTokens read from it, which never overlap the input ones. CostUsd adds up the calls that
/// have a cost; CallsWithoutCost counts those from before the prices, whose tokens are counted without money.
/// </summary>
public sealed record ChatModelCallsDto(
    int Calls,
    long InputTokens,
    long OutputTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    decimal CostUsd,
    int CallsWithoutCost);

/// <summary>The embedding model's calls of one purpose; the cost as for the chat's.</summary>
public sealed record EmbeddingModelCallsDto(int Calls, long Tokens, decimal CostUsd, int CallsWithoutCost);
