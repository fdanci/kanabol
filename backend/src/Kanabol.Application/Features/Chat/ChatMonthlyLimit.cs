using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Settings;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat;

/// <summary>
/// The monthly limit (SPEC section 23.5): what the current calendar month's calls to the models cost, on the work
/// schedule's clock, against Chat:MonthlyLimitUsd. It reads the calls' rows, as the calculator does (section 23.4), so
/// the chat, the searches and the vectorization all count, the calls of deleted conversations and of questions that
/// weren't saved too; a call written before the prices has no cost and adds nothing. The chat reads it before each
/// question, and the calculator shows it. One SQL, and no call to a model.
/// </summary>
public sealed class ChatMonthlyLimit(ICallTotals totals, IOptions<ChatOptions> options, IOptions<ScheduleOptions> schedule, IClock clock)
{
    public async Task<ChatCostMonthDto> ReadAsync(CancellationToken ct)
    {
        var zone = schedule.Value.Zone();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, zone).DateTime);
        var first = new DateOnly(today.Year, today.Month, 1);
        var next = first.AddMonths(1);
        var calls = await totals.SumAsync([ToolPeriod.StartOf(first, zone)], ToolPeriod.StartOf(next, zone), ct);
        var cost = calls.Sum(call => call.CostUsd);
        var limit = options.Value.MonthlyLimitUsd;
        return new ChatCostMonthDto(first, next.AddDays(-1), cost, limit, limit is { } most && cost >= most);
    }
}
