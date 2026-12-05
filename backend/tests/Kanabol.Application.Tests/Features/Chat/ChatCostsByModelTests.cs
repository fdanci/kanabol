using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Queries.GetChatCosts;
using Kanabol.Application.Tests.Support;
using Kanabol.Domain.Chat;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 25.6: the cost calculator also adds up the chat's calls of the whole period by the model on their rows,
/// with no migration. Every model of Chat:Models has its row, those without calls too, then each model with calls
/// outside the list, without a name; the most expensive first, then the list's order, then the id. The rows add up to
/// the chat's total, and a row matches a model of the list by its id, exactly. With the chat off, as the calculator
/// works then too. On a real PostgreSQL, since the SQL adds up.
/// </summary>
public sealed class ChatCostsByModelTests(PostgresFixture postgres) : HandlerTest(postgres)
{
    private const string Haiku = "claude-haiku-5-5";
    private const string Sonnet = "claude-sonnet-5-5";
    private const string Opus = "claude-opus-5-5";

    private static readonly DateTimeOffset _now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    protected override void ConfigureServices(IServiceCollection services) =>
        services.Configure<ChatOptions>(options =>
        {
            options.MonthlyLimitUsd = 10m;
            options.Models =
            [
                FakeChatModel.Model(Haiku, "Haiku 5.5"),
                new ChatModelOptions(),
                FakeChatModel.Model(Sonnet, "Sonnet 5.5", "high"),
                FakeChatModel.Model(Opus, "Opus 5.5"),
            ];
        });

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        Clock.UtcNow.Returns(_now);
    }

    private static DateOnly Day(int day) => new(2026, 12, day);

    private static ChatCall Call(string model, int day, int input, int output, decimal cost, int cacheWrite = 0, int cacheRead = 0) =>
        new(model, input, output, cacheWrite, cacheRead, cost, new DateTimeOffset(2026, 12, day, 10, 0, 0, TimeSpan.Zero));

    private async Task Written(params ChatCall[] calls)
    {
        await using var db = Postgres.CreateContext();
        db.ChatCalls.AddRange(calls);
        await db.SaveChangesAsync();
    }

    private async Task<ChatCostsDto> CostsOf(GetChatCostsQuery query)
    {
        var result = await Get<IQueryHandler<GetChatCostsQuery, ChatCostsDto>>().Handle(query, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    [Fact]
    public async Task Models_GivesEveryModelOfTheList_ThenThoseOutsideIt_TheMostExpensiveFirst()
    {
        await Written(
            Call(Haiku, 1, 1000, 100, 0.001m),
            Call(Opus, 2, 3000, 300, 0.018m, cacheWrite: 3300, cacheRead: 0),
            Call(Opus, 3, 200, 300, 0.012m, cacheWrite: 0, cacheRead: 3300),
            Call("claude-opus-4-8", 3, 2000, 200, 0.002m));

        var costs = await CostsOf(new GetChatCostsQuery(Day(1), Day(4), ChatCostStep.Day));

        costs.Models.Should().BeEquivalentTo(
            [
                new ChatModelCostsDto(Opus, "Opus 5.5", 2, 3200, 600, 3300, 3300, 0.030m, 0),
                new ChatModelCostsDto("claude-opus-4-8", null, 1, 2000, 200, 0, 0, 0.002m, 0),
                new ChatModelCostsDto(Haiku, "Haiku 5.5", 1, 1000, 100, 0, 0, 0.001m, 0),
                new ChatModelCostsDto(Sonnet, "Sonnet 5.5", 0, 0, 0, 0, 0, 0m, 0),
            ],
            options => options.WithStrictOrdering());
        costs.Models.Sum(model => model.CostUsd).Should().Be(costs.Total.Chat.CostUsd);
        costs.Models.Sum(model => model.Calls).Should().Be(costs.Total.Chat.Calls);
    }

    // At the same cost, the list's order, then the ones outside it by id; a call from before the prices costs nothing.
    [Fact]
    public async Task Models_AtTheSameCost_FollowTheListsOrder_ThenTheIdsOfThoseOutside()
    {
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO chat_calls (id, model, input_tokens, output_tokens, called_at) VALUES ({Guid.CreateVersion7()}, 'claude-b', 10, 1, {_now}), ({Guid.CreateVersion7()}, 'claude-a', 20, 2, {_now})");
        }

        var costs = await CostsOf(new GetChatCostsQuery(Day(5), Day(5)));

        costs.Models.Select(model => (model.Id, model.CallsWithoutCost)).Should().Equal(
            (Haiku, 0), (Sonnet, 0), (Opus, 0), ("claude-a", 1), ("claude-b", 1));
    }

    // The row keeps the provider's name; a name that differs in case is another model, without a name of its own.
    [Fact]
    public async Task Models_MatchTheListByTheIdExactly_AndOnlyInThePeriod()
    {
        await Written(
            Call("Claude-Sonnet-5-5", 2, 100, 10, 0.004m),
            Call(Sonnet, 2, 100, 10, 0.003m),
            Call(Sonnet, 6, 100, 10, 9m));

        var costs = await CostsOf(new GetChatCostsQuery(Day(1), Day(5)));

        costs.Models.Take(2).Select(model => (model.Id, model.Name, model.CostUsd)).Should().Equal(
            ("Claude-Sonnet-5-5", (string?)null, 0.004m), (Sonnet, "Sonnet 5.5", 0.003m));
    }

    [Fact]
    public async Task Models_WithoutCalls_AreTheListsModels_AllZero()
    {
        var costs = await CostsOf(new GetChatCostsQuery(Day(1), Day(5)));

        costs.Models.Select(model => model.Id).Should().Equal(Haiku, Sonnet, Opus);
        costs.Models.Should().OnlyContain(model => model.Calls == 0 && model.CostUsd == 0m);
    }
}
