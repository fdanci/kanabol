using Kanabol.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Infrastructure.Persistence;

/// <summary>
/// The calculator's SQL (SPEC section 23.4): each row goes to its period by width_bucket over the periods' starts, so
/// the periods come from the caller, on whatever clock it cut them, and PostgreSQL only adds up. The chat's calls are
/// one kind, with their tokens apart by price, the prompt cache's included; the embedding model's are split by their
/// purpose, Search or Vectorization, as they are written, and have no cache.
/// </summary>
public sealed class CallTotals(AppDbContext db) : ICallTotals
{
    public async Task<IReadOnlyList<PeriodCalls>> SumAsync(IReadOnlyList<DateTimeOffset> starts, DateTimeOffset end, CancellationToken ct)
    {
        if (starts.Count == 0)
        {
            return [];
        }

        // In UTC: Npgsql writes only those to a timestamptz.
        var bounds = starts.Select(start => start.ToUniversalTime()).ToArray();
        var from = bounds[0];
        var until = end.ToUniversalTime();
        var rows = await db.Database.SqlQuery<CallTotalsRow>($"""
            SELECT width_bucket(called_at, {bounds}) - 1 AS period, 'Chat' AS kind, count(*)::int AS calls,
                   sum(input_tokens)::bigint AS input_tokens, sum(output_tokens)::bigint AS output_tokens,
                   sum(cache_write_tokens)::bigint AS cache_write_tokens, sum(cache_read_tokens)::bigint AS cache_read_tokens,
                   coalesce(sum(cost_usd), 0) AS cost_usd, (count(*) FILTER (WHERE cost_usd IS NULL))::int AS calls_without_cost
            FROM chat_calls
            WHERE called_at >= {from} AND called_at < {until}
            GROUP BY 1
            UNION ALL
            SELECT width_bucket(called_at, {bounds}) - 1, purpose, count(*)::int,
                   sum(tokens)::bigint, 0::bigint,
                   0::bigint, 0::bigint,
                   coalesce(sum(cost_usd), 0), (count(*) FILTER (WHERE cost_usd IS NULL))::int
            FROM embedding_calls
            WHERE called_at >= {from} AND called_at < {until}
            GROUP BY 1, 2
            """).ToListAsync(ct);

        return
        [
            .. rows.Select(row => new PeriodCalls(
                row.Period,
                Enum.Parse<CallKind>(row.Kind),
                row.Calls,
                row.InputTokens,
                row.OutputTokens,
                row.CacheWriteTokens,
                row.CacheReadTokens,
                row.CostUsd,
                row.CallsWithoutCost)),
        ];
    }

    /// <summary>The same sums over the whole span, by the model on the rows (SPEC section 25.6), ordered by it.</summary>
    public async Task<IReadOnlyList<ModelCalls>> SumByModelAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken ct)
    {
        var (start, end) = (from.ToUniversalTime(), until.ToUniversalTime());
        var rows = await db.Database.SqlQuery<ModelTotalsRow>($"""
            SELECT model, count(*)::int AS calls,
                   sum(input_tokens)::bigint AS input_tokens, sum(output_tokens)::bigint AS output_tokens,
                   sum(cache_write_tokens)::bigint AS cache_write_tokens, sum(cache_read_tokens)::bigint AS cache_read_tokens,
                   coalesce(sum(cost_usd), 0) AS cost_usd, (count(*) FILTER (WHERE cost_usd IS NULL))::int AS calls_without_cost
            FROM chat_calls
            WHERE called_at >= {start} AND called_at < {end}
            GROUP BY model
            ORDER BY model
            """).ToListAsync(ct);

        return
        [
            .. rows.Select(row => new ModelCalls(
                row.Model,
                row.Calls,
                row.InputTokens,
                row.OutputTokens,
                row.CacheWriteTokens,
                row.CacheReadTokens,
                row.CostUsd,
                row.CallsWithoutCost)),
        ];
    }
}

/// <summary>One row of the SQL by model; the model is the text on the rows, matched to Chat:Models by the caller.</summary>
internal sealed record ModelTotalsRow(
    string Model,
    int Calls,
    long InputTokens,
    long OutputTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    decimal CostUsd,
    int CallsWithoutCost);

/// <summary>One row of the calculator's SQL, before its kind is read.</summary>
internal sealed record CallTotalsRow(
    int Period,
    string Kind,
    int Calls,
    long InputTokens,
    long OutputTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    decimal CostUsd,
    int CallsWithoutCost);
