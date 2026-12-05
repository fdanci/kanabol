using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Queries.GetChatCosts;
using Kanabol.Application.Tests.Support;
using Kanabol.Domain.Chat;
using Kanabol.Domain.Search;
using Kanabol.Tests.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 23.4: the cost calculator adds up the calls' rows by calendar month or by day, on the work schedule's
/// clock (Europe/Bucharest here, +03:00 until 25 October 2026 and +02:00 after), the chat apart from the embedding
/// model, with its tokens apart by price, and that by purpose. Every period is there, even without calls; a month is
/// cut to the period at its ends.
/// The calls written before the prices count their tokens, without money. Whatever the period, the current month is
/// there against the monthly limit (section 23.5), here with the chat off and the limit set. On a real PostgreSQL,
/// since the SQL adds up.
/// </summary>
public sealed class ChatCostsTests(PostgresFixture postgres) : HandlerTest(postgres)
{
    private const decimal Limit = 0.03m;

    private static readonly DateTimeOffset _now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static readonly ChatModelCallsDto _noChat = new(0, 0, 0, 0, 0, 0m, 0);

    private static readonly EmbeddingModelCallsDto _noEmbedding = new(0, 0, 0m, 0);

    protected override void ConfigureServices(IServiceCollection services) =>
        services.Configure<ChatOptions>(options => options.MonthlyLimitUsd = Limit);

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        Clock.UtcNow.Returns(_now);
    }

    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute) => new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    private static ChatCall Chat(DateTimeOffset at, int input, int output, decimal cost, int cacheWrite = 0, int cacheRead = 0) =>
        new("claude-opus-5-5", input, output, cacheWrite, cacheRead, cost, at);

    private static EmbeddingCall Embedding(EmbeddingPurpose purpose, DateTimeOffset at, int tokens, decimal cost) =>
        new(purpose, "text-embedding-3-small", 1, tokens, cost, at);

    private async Task Written(params object[] calls)
    {
        await using var db = Postgres.CreateContext();
        db.AddRange(calls);
        await db.SaveChangesAsync();
    }

    private Task<Result<ChatCostsDto>> Costs(GetChatCostsQuery query) =>
        Get<IQueryHandler<GetChatCostsQuery, ChatCostsDto>>().Handle(query, CancellationToken.None);

    private async Task<ChatCostsDto> CostsOf(GetChatCostsQuery query)
    {
        var result = await Costs(query);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    [Fact]
    public async Task ByMonth_AddsUpEachKind_InTheMonthOfTheSchedulesClock()
    {
        await Written(
            Chat(Utc(2026, 9, 30, 20, 59), 9, 9, 9m), // 30 September, 23:59 in Bucharest: before the period
            Embedding(EmbeddingPurpose.Vectorization, Utc(2026, 9, 30, 21, 0), 5000, 0.000125m), // 1 October, 00:00
            Chat(Utc(2026, 10, 31, 21, 59), 1000, 100, 0.006m), // 31 October, 23:59, past the change to +02:00
            Chat(Utc(2026, 10, 31, 22, 0), 2000, 200, 0.012m), // 1 November, 00:00
            Embedding(EmbeddingPurpose.Search, Utc(2026, 11, 30, 22, 0), 12, 0.0000003m), // 1 December, 00:00
            Chat(Utc(2026, 12, 2, 21, 59), 3000, 300, 0.018m), // 2 December, 23:59
            Chat(Utc(2026, 12, 2, 22, 0), 9, 9, 9m)); // 3 December, 00:00: after the period

        var costs = await CostsOf(new GetChatCostsQuery(Day(2026, 10, 1), Day(2026, 12, 2)));

        costs.Should().BeEquivalentTo(
            new ChatCostsDto(
                Day(2026, 10, 1),
                Day(2026, 12, 2),
                ChatCostStep.Month,
                "Europe/Bucharest",
                new ChatCostPeriodDto(
                    Day(2026, 10, 1),
                    Day(2026, 12, 2),
                    new ChatModelCallsDto(3, 6000, 600, 0, 0, 0.036m, 0),
                    new EmbeddingModelCallsDto(1, 12, 0.0000003m, 0),
                    new EmbeddingModelCallsDto(1, 5000, 0.000125m, 0),
                    0.0361253m,
                    0),
                [
                    new ChatCostPeriodDto(Day(2026, 10, 1), Day(2026, 10, 31), new ChatModelCallsDto(1, 1000, 100, 0, 0, 0.006m, 0), _noEmbedding, new EmbeddingModelCallsDto(1, 5000, 0.000125m, 0), 0.006125m, 0),
                    new ChatCostPeriodDto(Day(2026, 11, 1), Day(2026, 11, 30), new ChatModelCallsDto(1, 2000, 200, 0, 0, 0.012m, 0), _noEmbedding, _noEmbedding, 0.012m, 0),
                    new ChatCostPeriodDto(Day(2026, 12, 1), Day(2026, 12, 2), new ChatModelCallsDto(1, 3000, 300, 0, 0, 0.018m, 0), new EmbeddingModelCallsDto(1, 12, 0.0000003m, 0), _noEmbedding, 0.0180003m, 0),
                ],
                costs.CurrentMonth,
                [new ChatModelCostsDto("claude-opus-5-5", null, 3, 6000, 600, 0, 0, 0.036m, 0)]),
            options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task ByDay_GivesEveryDay_TheOnesWithoutCallsToo()
    {
        await Written(
            Chat(Utc(2026, 12, 1, 9, 0), 1000, 100, 0.006m),
            Chat(Utc(2026, 12, 1, 15, 0), 2000, 200, 0.012m),
            Embedding(EmbeddingPurpose.Search, Utc(2026, 12, 3, 9, 0), 12, 0.0000003m));

        var costs = await CostsOf(new GetChatCostsQuery(Day(2026, 12, 1), Day(2026, 12, 3), ChatCostStep.Day));

        costs.By.Should().Be(ChatCostStep.Day);
        costs.Periods.Should().BeEquivalentTo(
            [
                new ChatCostPeriodDto(Day(2026, 12, 1), Day(2026, 12, 1), new ChatModelCallsDto(2, 3000, 300, 0, 0, 0.018m, 0), _noEmbedding, _noEmbedding, 0.018m, 0),
                new ChatCostPeriodDto(Day(2026, 12, 2), Day(2026, 12, 2), _noChat, _noEmbedding, _noEmbedding, 0m, 0),
                new ChatCostPeriodDto(Day(2026, 12, 3), Day(2026, 12, 3), _noChat, new EmbeddingModelCallsDto(1, 12, 0.0000003m, 0), _noEmbedding, 0.0000003m, 0),
            ],
            options => options.WithStrictOrdering());
        costs.Total.CostUsd.Should().Be(0.0180003m);
    }

    [Fact]
    public async Task ByMonth_WithoutAPeriod_GivesThisMonthAndThe11BeforeIt_UpToToday()
    {
        var costs = await CostsOf(new GetChatCostsQuery());

        costs.From.Should().Be(Day(2026, 1, 1));
        costs.To.Should().Be(Day(2026, 12, 2));
        costs.Periods.Select(period => (period.From, period.To)).Should().HaveCount(12)
            .And.StartWith((Day(2026, 1, 1), Day(2026, 1, 31)))
            .And.EndWith((Day(2026, 12, 1), Day(2026, 12, 2)));
        costs.Periods.Select(period => period.From.Month).Should().Equal(Enumerable.Range(1, 12));
    }

    // At 00:30 on 1 December in Bucharest it is still 30 November in UTC: today is the schedule's.
    [Fact]
    public async Task ByDay_WithoutAPeriod_GivesThisMonth_OnTheSchedulesClock()
    {
        Clock.UtcNow.Returns(Utc(2026, 11, 30, 22, 30));

        var costs = await CostsOf(new GetChatCostsQuery(By: ChatCostStep.Day));

        costs.From.Should().Be(Day(2026, 12, 1));
        costs.To.Should().Be(Day(2026, 12, 1));
        costs.Periods.Should().ContainSingle();
    }

    [Fact]
    public async Task AMonth_IsCutToThePeriod_AtItsEnds()
    {
        await Written(
            Chat(Utc(2026, 11, 14, 21, 59), 9, 9, 9m), // 14 November, 23:59: before the period
            Chat(Utc(2026, 11, 14, 22, 0), 1000, 100, 0.006m), // 15 November, 00:00
            Chat(Utc(2027, 1, 10, 12, 0), 2000, 200, 0.012m));

        var costs = await CostsOf(new GetChatCostsQuery(Day(2026, 11, 15), Day(2027, 1, 10)));

        costs.Periods.Select(period => (period.From, period.To, period.Chat.Calls)).Should().Equal(
            (Day(2026, 11, 15), Day(2026, 11, 30), 1),
            (Day(2026, 12, 1), Day(2026, 12, 31), 0),
            (Day(2027, 1, 1), Day(2027, 1, 10), 1));
    }

    // SPEC section 23.3: the chat's tokens apart by price, as the provider bills them. Each question's first round writes
    // the instructions and the tools into the prompt cache, the next rounds read them from it; the next day's
    // instructions have another date, so they're written again.
    [Fact]
    public async Task TheChatsCacheTokens_AreAddedUpApartFromTheInputOnes_EachInItsPeriod()
    {
        await Written(
            Chat(Utc(2026, 12, 1, 9, 0), 46, 120, 0.019359m, cacheWrite: 3355),
            Chat(Utc(2026, 12, 1, 9, 1), 230, 300, 0.007591m, cacheRead: 3355),
            Chat(Utc(2026, 12, 1, 9, 2), 520, 250, 0.007751m, cacheRead: 3355),
            Chat(Utc(2026, 12, 2, 9, 0), 50, 80, 0.0186m, cacheWrite: 3360));

        var costs = await CostsOf(new GetChatCostsQuery(Day(2026, 12, 1), Day(2026, 12, 2), ChatCostStep.Day));

        costs.Periods.Select(period => period.Chat).Should().Equal(
            new ChatModelCallsDto(3, 796, 670, 3355, 6710, 0.034701m, 0),
            new ChatModelCallsDto(1, 50, 80, 3360, 0, 0.0186m, 0));
        costs.Total.Chat.Should().Be(new ChatModelCallsDto(4, 846, 750, 6715, 6710, 0.053301m, 0));
    }

    // SPEC section 23.3: the rows from before the prices have no cost; their tokens count, without money. They come from
    // before the prompt cache too, and have none of its tokens.
    [Fact]
    public async Task TheCallsWrittenBeforeThePrices_CountTheirTokens_WithoutMoney()
    {
        await Written(Chat(Utc(2026, 12, 1, 12, 0), 1000, 100, 0.006m));
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO chat_calls (id, model, input_tokens, output_tokens, called_at) VALUES ({Guid.CreateVersion7()}, 'claude-opus-5-5', 3401, 120, {Utc(2026, 12, 1, 9, 0)})");
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO embedding_calls (id, purpose, model, text_count, tokens, called_at) VALUES ({Guid.CreateVersion7()}, 'Vectorization', 'text-embedding-3-small', 3, 700, {Utc(2026, 12, 1, 9, 0)})");
        }

        var costs = await CostsOf(new GetChatCostsQuery(Day(2026, 12, 1), Day(2026, 12, 1)));

        costs.Total.Should().BeEquivalentTo(new ChatCostPeriodDto(
            Day(2026, 12, 1),
            Day(2026, 12, 1),
            new ChatModelCallsDto(2, 4401, 220, 0, 0, 0.006m, 1),
            _noEmbedding,
            new EmbeddingModelCallsDto(1, 700, 0m, 1),
            0.006m,
            2));
    }

    [Fact]
    public async Task WithoutCalls_EveryPeriodIsZero()
    {
        var costs = await CostsOf(new GetChatCostsQuery(Day(2026, 12, 1), Day(2026, 12, 2), ChatCostStep.Day));

        costs.Periods.Should().HaveCount(2).And.OnlyContain(period =>
            period.Chat == _noChat && period.Search == _noEmbedding && period.Vectorization == _noEmbedding && period.CostUsd == 0m);
        costs.Total.CostUsd.Should().Be(0m);
    }

    [Theory]
    [InlineData("2026-12-01", null)]
    [InlineData(null, "2026-12-01")]
    [InlineData("2026-12-02", "2026-12-01")]
    [InlineData("2026-01-01", "2027-01-02")]
    public async Task APeriodThatIsntOne_IsInvalid(string? from, string? to)
    {
        var result = await Costs(new GetChatCostsQuery(Parse(from), Parse(to)));

        result.Error.Code.Should().Be("Validation");
    }

    [Theory]
    [InlineData("2026-12-01", "2026-12-01", 1)]
    [InlineData("2026-01-01", "2027-01-01", 13)]
    public async Task APeriodOfOneDay_OrOfAsManyAsTheCalculatorTakes_IsValid(string from, string to, int months)
    {
        var costs = await CostsOf(new GetChatCostsQuery(Parse(from), Parse(to)));

        costs.Periods.Should().HaveCount(months);
    }

    [Fact]
    public async Task AStepThatIsntOne_IsInvalid()
    {
        var result = await Costs(new GetChatCostsQuery(By: (ChatCostStep)7));

        result.Error.Code.Should().Be("Validation");
    }

    // SPEC section 23.5: whatever the period asked for, the current month against the limit, as the chat reads it.
    // At 00:30 on 1 December in Bucharest it is still 30 November in UTC; the month is the schedule's.
    [Fact]
    public async Task CurrentMonth_IsThisMonthOnTheSchedulesClock_AgainstTheLimit_WhateverThePeriod()
    {
        Clock.UtcNow.Returns(Utc(2026, 11, 30, 22, 30));
        await Written(
            Chat(Utc(2026, 11, 30, 21, 59), 9, 9, 9m), // 30 November, 23:59: last month
            Embedding(EmbeddingPurpose.Vectorization, Utc(2026, 11, 30, 22, 0), 5000, 0.01m), // 1 December, 00:00
            Chat(Utc(2026, 11, 30, 22, 10), 2000, 100, 0.015m),
            Embedding(EmbeddingPurpose.Search, Utc(2026, 11, 30, 22, 20), 12, 0.005m));

        var costs = await CostsOf(new GetChatCostsQuery(Day(2026, 10, 1), Day(2026, 10, 31)));

        costs.CurrentMonth.Should().Be(new ChatCostMonthDto(Day(2026, 12, 1), Day(2026, 12, 31), 0.03m, Limit, Reached: true));
        costs.Total.CostUsd.Should().Be(0m);
    }

    [Fact]
    public async Task CurrentMonth_UnderTheLimit_IsntReached()
    {
        await Written(Chat(Utc(2026, 12, 1, 9, 0), 1000, 100, Limit - 0.0000001m));

        var costs = await CostsOf(new GetChatCostsQuery());

        costs.CurrentMonth.Should().Be(new ChatCostMonthDto(Day(2026, 12, 1), Day(2026, 12, 31), Limit - 0.0000001m, Limit, Reached: false));
    }

    private static DateOnly? Parse(string? day) => day is null ? null : DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture);
}
