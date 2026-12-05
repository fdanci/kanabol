using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Queries.GetChatStatus;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Settings;
using Kanabol.Domain.Chat;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC sections 24.2 and 25.5: the chat's state, in the order a question meets it. Off comes first, and then the limit
/// isn't read at all, and there is no model; on, the month is read once, as before a question, and reached at the
/// limit or over it, with the models of Chat:Models and the default one. The sums of the month are ChatMonthlyLimit's,
/// tested with the question (AskChatMonthlyLimitTests); here the rows are a fake, and the default model's row is
/// real.
/// </summary>
public sealed class ChatStatusTests(PostgresFixture postgres) : PostgresTest(postgres)
{
    private const decimal Limit = 1m;

    private static readonly ChatModelOptions _haiku = FakeChatModel.Model("claude-haiku-5-5", "Haiku 5.5");
    private static readonly ChatModelOptions _sonnet = FakeChatModel.Model("claude-sonnet-5-5", "Sonnet 5.5", "high");

    private readonly ICallTotals _totals = Substitute.For<ICallTotals>();
    private readonly IClock _clock = Substitute.For<IClock>();

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _clock.UtcNow.Returns(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
        ThisMonthCost(0m);
    }

    private void ThisMonthCost(decimal costUsd) =>
        _totals.SumAsync(Arg.Any<IReadOnlyList<DateTimeOffset>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([new PeriodCalls(0, CallKind.Chat, 1, 3400, 100, 0, 0, costUsd, 0)]);

    private async Task<ChatStatusDto> Status(bool enabled, params ChatModelOptions[] models) => await Status(enabled, filesEnabled: false, models);

    private async Task<ChatStatusDto> Status(bool enabled, bool filesEnabled, params ChatModelOptions[] models)
    {
        var embeddings = Options.Create(new EmbeddingsOptions { Enabled = true, FilesEnabled = filesEnabled });
        var options = Options.Create(new ChatOptions
        {
            Enabled = enabled,
            Models = models.Length > 0 ? [.. models] : [_haiku, _sonnet],
            MonthlyLimitUsd = Limit,
        });
        var limit = new ChatMonthlyLimit(_totals, options, Options.Create(new ScheduleOptions()), _clock);
        await using var db = Postgres.CreateContext();
        var result = await new GetChatStatusQueryHandler(db, options, embeddings, limit).Handle(new GetChatStatusQuery(), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        return result.Value;
    }

    // The row as the settings leave it; who chose it doesn't matter here.
    private async Task Chosen(string model)
    {
        await using var db = Postgres.CreateContext();
        await db.Database.ExecuteSqlAsync($"INSERT INTO chat_settings (id, default_model) VALUES ({ChatSettings.TheId}, {model})");
    }

    [Fact]
    public async Task Handle_WithTheChatOff_IsOff_WithNoModel_AndDoesntReadTheMonth_EvenOverTheLimit()
    {
        ThisMonthCost(Limit * 2);

        var status = await Status(enabled: false, filesEnabled: true);

        status.Should().BeEquivalentTo(new ChatStatusDto(Enabled: false, MonthlyLimitReached: false, [], DefaultModel: null, FilesInSearch: false));
        await _totals.DidNotReceive().SumAsync(Arg.Any<IReadOnlyList<DateTimeOffset>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WithTheChatOn_UnderTheLimit_IsOn_AndNotReached()
    {
        ThisMonthCost(Limit - 0.01m);

        var status = await Status(enabled: true);

        (status.Enabled, status.MonthlyLimitReached).Should().Be((true, false));
        await _totals.Received(1).SumAsync(Arg.Any<IReadOnlyList<DateTimeOffset>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Handle_WithTheChatOn_SaysWhetherTheFilesAreInTheSearch(bool filesEnabled) =>
        (await Status(enabled: true, filesEnabled)).FilesInSearch.Should().Be(filesEnabled);

    [Fact]
    public async Task Handle_WithTheChatOn_AtTheLimit_IsReached()
    {
        ThisMonthCost(Limit);

        (await Status(enabled: true)).MonthlyLimitReached.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WithTheChatOn_OverTheLimit_IsReached()
    {
        ThisMonthCost(Limit + 0.5m);

        (await Status(enabled: true)).MonthlyLimitReached.Should().BeTrue();
    }

    // Compose's empty slots are no model (SPEC section 25.1), and no price comes out: a name isn't money.
    [Fact]
    public async Task Handle_WithTheChatOn_GivesTheModelsInTheirOrder_WithoutTheEmptySlots_AndTheFirstAsDefault()
    {
        var status = await Status(enabled: true, _sonnet, new ChatModelOptions(), _haiku);

        status.Models.Should().Equal(new ChatModelDto("claude-sonnet-5-5", "Sonnet 5.5"), new ChatModelDto("claude-haiku-5-5", "Haiku 5.5"));
        status.DefaultModel.Should().Be("claude-sonnet-5-5");
    }

    [Fact]
    public async Task Handle_AfterTheAdminChoseAModel_GivesItAsDefault()
    {
        await Chosen("claude-sonnet-5-5");

        (await Status(enabled: true)).DefaultModel.Should().Be("claude-sonnet-5-5");
    }

    // The row isn't rewritten: the model is the default again once it's back in the list (SPEC section 25.2).
    [Fact]
    public async Task Handle_WhenTheChosenModelLeftTheList_GivesTheFirst()
    {
        await Chosen("claude-opus-5-5");

        (await Status(enabled: true)).DefaultModel.Should().Be("claude-haiku-5-5");
    }
}
