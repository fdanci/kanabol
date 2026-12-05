using Kanabol.Domain.Chat;
using Kanabol.Domain.Search;
using Kanabol.Tests.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Application.Tests.Database;

/// <summary>
/// The cost of each call on a real PostgreSQL (SPEC section 23.3): a numeric with no limit on its digits, so a cost
/// comes back exactly as it was written, however small, and a sum of many is exact too. The rows written before
/// step 4 have no cost, and read as such. A saved question's cost (section 23.2) is the same kind of column. A chat
/// call's tokens come back apart by price, the prompt cache's in their own columns, 0 on the rows from before it.
/// </summary>
public sealed class CallCostPersistenceTests(PostgresFixture postgres) : PostgresTest(postgres)
{
    private static readonly DateTimeOffset _now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TheCostOfEachCall_ComesBackExactlyAsItWasWritten()
    {
        await using (var db = Postgres.CreateContext())
        {
            db.ChatCalls.Add(new ChatCall("claude-opus-5-5", 3401, 120, 0, 0, 0.016004m, _now));
            db.EmbeddingCalls.Add(new EmbeddingCall(EmbeddingPurpose.Search, "text-embedding-3-small", 1, 12, 0.0000003m, _now));
            await db.SaveChangesAsync();
        }

        await using var read = Postgres.CreateContext();
        (await read.ChatCalls.SingleAsync()).CostUsd.Should().Be(0.016004m);
        (await read.EmbeddingCalls.SingleAsync()).CostUsd.Should().Be(0.0000003m);
    }

    // A numeric(18, 6), say, would round this one to 0 without a word.
    [Fact]
    public async Task ACostWithManyDecimals_IsntRounded()
    {
        const decimal cost = 0.000000000123456789m;
        await using (var db = Postgres.CreateContext())
        {
            db.EmbeddingCalls.Add(new EmbeddingCall(EmbeddingPurpose.Search, "text-embedding-3-small", 1, 1, cost, _now));
            await db.SaveChangesAsync();
        }

        await using var read = Postgres.CreateContext();
        (await read.EmbeddingCalls.SingleAsync()).CostUsd.Should().Be(cost);
    }

    [Fact]
    public async Task TheSumOfManySmallCosts_IsExact()
    {
        await using (var db = Postgres.CreateContext())
        {
            db.EmbeddingCalls.AddRange(Enumerable.Range(0, 1000).Select(_ =>
                new EmbeddingCall(EmbeddingPurpose.Search, "text-embedding-3-small", 1, 12, 0.0000003m, _now)));
            await db.SaveChangesAsync();
        }

        await using var read = Postgres.CreateContext();
        var month = await read.EmbeddingCalls.SumAsync(call => call.CostUsd);

        month.Should().Be(0.0003m);
    }

    [Fact]
    public async Task ARowWrittenBeforeThePrices_HasNoCost()
    {
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO chat_calls (id, model, input_tokens, output_tokens, called_at) VALUES ({Guid.CreateVersion7()}, 'claude-opus-5-5', 3401, 120, {_now})");
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO embedding_calls (id, purpose, model, text_count, tokens, called_at) VALUES ({Guid.CreateVersion7()}, 'Search', 'text-embedding-3-small', 1, 12, {_now})");
        }

        await using var read = Postgres.CreateContext();
        (await read.ChatCalls.SingleAsync()).CostUsd.Should().BeNull();
        (await read.EmbeddingCalls.SingleAsync()).CostUsd.Should().BeNull();
    }

    [Fact]
    public async Task AChatCallsTokens_ComeBackApartByPrice()
    {
        await using (var db = Postgres.CreateContext())
        {
            db.ChatCalls.Add(new ChatCall("claude-opus-5-5", 46, 333, 120, 3355, 0.008115m, _now));
            await db.SaveChangesAsync();
        }

        await using var read = Postgres.CreateContext();
        (await read.ChatCalls.SingleAsync()).Should().BeEquivalentTo(
            new { InputTokens = 46, OutputTokens = 333, CacheWriteTokens = 120, CacheReadTokens = 3355, CostUsd = (decimal?)0.008115m });
    }

    // The calls from before the prompt cache neither wrote into it nor read from it: 0 is the truth for them.
    [Fact]
    public async Task ARowWrittenBeforeTheCache_HasNoCacheTokens()
    {
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO chat_calls (id, model, input_tokens, output_tokens, cost_usd, called_at) VALUES ({Guid.CreateVersion7()}, 'claude-opus-5-5', 3401, 120, 0.016004, {_now})");
        }

        await using var read = Postgres.CreateContext();
        (await read.ChatCalls.SingleAsync()).Should().BeEquivalentTo(
            new { InputTokens = 3401, OutputTokens = 120, CacheWriteTokens = 0, CacheReadTokens = 0, CostUsd = (decimal?)0.016004m });
    }

    [Theory]
    [InlineData("cache_write_tokens")]
    [InlineData("cache_read_tokens")]
    public async Task TheCacheTokenColumns_AreIntegers_NeverEmpty_0ByDefault(string column)
    {
        await using var db = Postgres.CreateContext();
        var definition = await db.Database
            .SqlQuery<string>($"SELECT data_type || '|' || is_nullable || '|' || coalesce(column_default, '') AS \"Value\" FROM information_schema.columns WHERE table_name = 'chat_calls' AND column_name = {column}")
            .SingleAsync();

        definition.Should().Be("integer|NO|0");
    }

    [Theory]
    [InlineData("chat_calls")]
    [InlineData("embedding_calls")]
    [InlineData("chat_questions")]
    public async Task TheCostColumn_IsANumericWithNoLimitOnItsDigits(string table)
    {
        await using var db = Postgres.CreateContext();
        var column = await db.Database
            .SqlQuery<string>($"SELECT data_type || '|' || coalesce(numeric_precision::text, '') || '|' || is_nullable AS \"Value\" FROM information_schema.columns WHERE table_name = {table} AND column_name = 'cost_usd'")
            .SingleAsync();

        column.Should().Be("numeric||YES");
    }
}
