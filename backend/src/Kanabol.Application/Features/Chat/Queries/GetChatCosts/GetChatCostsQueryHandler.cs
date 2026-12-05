using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Settings;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Queries.GetChatCosts;

/// <summary>
/// The cost calculator (SPEC section 23.4), for chat.costs, checked on the endpoint. It reads the calls' rows, never
/// the saved questions: the rows hold every call that was paid, those of deleted conversations and of questions
/// that failed included (section 23.2). The periods are cut here, on the work schedule's clock, as the chat's tools
/// read days, and SQL only adds up. A month is a calendar month, cut to the period at its ends. It asks no model,
/// so it answers with the chat off too. Whatever the period, it also shows the current month against the monthly
/// limit, read as the chat reads it before each question (section 23.5), and the chat's calls of the whole period by
/// model, the models of Chat:Models first named, with the chat off too (section 25.6).
/// </summary>
public sealed class GetChatCostsQueryHandler(
    ICallTotals totals,
    ChatMonthlyLimit monthlyLimit,
    IOptions<ScheduleOptions> schedule,
    IOptions<ChatOptions> chat,
    IClock clock) : IQueryHandler<GetChatCostsQuery, ChatCostsDto>
{
    public async Task<Result<ChatCostsDto>> Handle(GetChatCostsQuery query, CancellationToken ct)
    {
        var zone = schedule.Value.Zone();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, zone).DateTime);
        var (from, to) = query is { From: { } first, To: { } last } ? (first, last) : Whole(today, query.By);
        var periods = Periods(from, to, query.By);
        var end = ToolPeriod.StartOf(to.AddDays(1), zone);
        var calls = await totals.SumAsync([.. periods.Select(period => ToolPeriod.StartOf(period.From, zone))], end, ct);
        var byModel = await totals.SumByModelAsync(ToolPeriod.StartOf(from, zone), end, ct);
        var month = await monthlyLimit.ReadAsync(ct);

        return new ChatCostsDto(
            from,
            to,
            query.By,
            schedule.Value.TimeZone,
            Period(from, to, calls),
            [.. periods.Select((period, index) => Period(period.From, period.To, calls.Where(call => call.Period == index)))],
            month,
            Models(byModel, chat.Value.AvailableModels));
    }

    /// <summary>
    /// Each model of the list, with zeros when it had no calls, then each one on the rows outside it, without a name
    /// (SPEC section 25.6): the most expensive first, then the list's order, then the id. A row matches a model of the
    /// list by its id, exactly.
    /// </summary>
    private static List<ChatModelCostsDto> Models(IReadOnlyList<ModelCalls> calls, IReadOnlyList<ChatModelOptions> listed)
    {
        var byId = calls.ToDictionary(call => call.Model, StringComparer.Ordinal);
        var known = listed.Select(model => model.Id).ToHashSet(StringComparer.Ordinal);
        var rows = listed
            .Select((model, place) => (Place: place, Row: Row(model.Id, string.IsNullOrWhiteSpace(model.Name) ? null : model.Name, byId.GetValueOrDefault(model.Id))))
            .Concat(calls.Where(call => !known.Contains(call.Model)).Select(call => (Place: int.MaxValue, Row: Row(call.Model, null, call))));
        return
        [
            .. rows.OrderByDescending(row => row.Row.CostUsd)
                .ThenBy(row => row.Place)
                .ThenBy(row => row.Row.Id, StringComparer.Ordinal)
                .Select(row => row.Row),
        ];
    }

    private static ChatModelCostsDto Row(string id, string? name, ModelCalls? calls) =>
        calls is null
            ? new ChatModelCostsDto(id, name, 0, 0, 0, 0, 0, 0m, 0)
            : new ChatModelCostsDto(
                id,
                name,
                calls.Calls,
                calls.InputTokens,
                calls.OutputTokens,
                calls.CacheWriteTokens,
                calls.CacheReadTokens,
                calls.CostUsd,
                calls.CallsWithoutCost);

    private static (DateOnly From, DateOnly To) Whole(DateOnly today, ChatCostStep by)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        return (by == ChatCostStep.Month ? month.AddMonths(1 - GetChatCostsQuery.DefaultMonths) : month, today);
    }

    /// <summary>Each day, or each calendar month cut to the period, from the first to the last.</summary>
    private static List<(DateOnly From, DateOnly To)> Periods(DateOnly from, DateOnly to, ChatCostStep by)
    {
        List<(DateOnly From, DateOnly To)> periods = [];
        for (var start = from; start <= to;)
        {
            var next = by == ChatCostStep.Day ? start.AddDays(1) : new DateOnly(start.Year, start.Month, 1).AddMonths(1);
            var end = next.AddDays(-1);
            periods.Add((start, end < to ? end : to));
            start = next;
        }

        return periods;
    }

    private static ChatCostPeriodDto Period(DateOnly from, DateOnly to, IEnumerable<PeriodCalls> calls)
    {
        var all = calls.ToList();
        var chat = Of(all, CallKind.Chat);
        var search = Of(all, CallKind.Search);
        var vectorization = Of(all, CallKind.Vectorization);
        return new ChatCostPeriodDto(
            from,
            to,
            new ChatModelCallsDto(
                chat.Calls,
                chat.InputTokens,
                chat.OutputTokens,
                chat.CacheWriteTokens,
                chat.CacheReadTokens,
                chat.CostUsd,
                chat.CallsWithoutCost),
            new EmbeddingModelCallsDto(search.Calls, search.InputTokens, search.CostUsd, search.CallsWithoutCost),
            new EmbeddingModelCallsDto(vectorization.Calls, vectorization.InputTokens, vectorization.CostUsd, vectorization.CallsWithoutCost),
            chat.CostUsd + search.CostUsd + vectorization.CostUsd,
            chat.CallsWithoutCost + search.CallsWithoutCost + vectorization.CallsWithoutCost);
    }

    /// <summary>The calls of one kind added up, over as many periods as they come from.</summary>
    private static PeriodCalls Of(List<PeriodCalls> calls, CallKind kind)
    {
        var ofKind = calls.Where(call => call.Kind == kind).ToList();
        return new PeriodCalls(
            0,
            kind,
            ofKind.Sum(call => call.Calls),
            ofKind.Sum(call => call.InputTokens),
            ofKind.Sum(call => call.OutputTokens),
            ofKind.Sum(call => call.CacheWriteTokens),
            ofKind.Sum(call => call.CacheReadTokens),
            ofKind.Sum(call => call.CostUsd),
            ofKind.Sum(call => call.CallsWithoutCost));
    }
}
