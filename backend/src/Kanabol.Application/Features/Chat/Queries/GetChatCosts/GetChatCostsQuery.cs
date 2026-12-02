using Kanabol.Application.Abstractions.Messaging;

namespace Kanabol.Application.Features.Chat.Queries.GetChatCosts;

/// <summary>
/// What the calls to the models cost, by month or by day (SPEC section 23.4). From and To are days, both included,
/// on the work schedule's clock, given together or not at all. Without them: by month, the current month and the
/// 11 before it; by day, the current month. Either way up to today.
/// </summary>
public sealed record GetChatCostsQuery(DateOnly? From = null, DateOnly? To = null, ChatCostStep By = ChatCostStep.Month)
    : IQuery<ChatCostsDto>
{
    /// <summary>A year, as for the reports, which also bounds the days of a period by day.</summary>
    public const int MaxDays = 366;

    /// <summary>The months shown by month without a period: a year, with the current month in it.</summary>
    public const int DefaultMonths = 12;
}
