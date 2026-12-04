using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Queries.GetChatStatus;
using Kanabol.Application.Features.Settings;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 24.2: the chat's state, in the order a question meets it. Off comes first, and then the limit isn't
/// read at all; on, the month is read once, as before a question, and reached at the limit or over it. The sums of
/// the month are ChatMonthlyLimit's, tested with the question (AskChatMonthlyLimitTests); here the rows are a fake.
/// </summary>
public sealed class ChatStatusTests
{
    private const decimal Limit = 1m;

    private readonly ICallTotals _totals = Substitute.For<ICallTotals>();
    private readonly IClock _clock = Substitute.For<IClock>();

    public ChatStatusTests() => _clock.UtcNow.Returns(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));

    private GetChatStatusQueryHandler Handler(bool enabled)
    {
        var options = Options.Create(new ChatOptions { Enabled = enabled, MonthlyLimitUsd = Limit });
        var limit = new ChatMonthlyLimit(_totals, options, Options.Create(new ScheduleOptions()), _clock);
        return new GetChatStatusQueryHandler(options, limit);
    }

    private void ThisMonthCost(decimal costUsd) =>
        _totals.SumAsync(Arg.Any<IReadOnlyList<DateTimeOffset>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([new PeriodCalls(0, CallKind.Chat, 1, 3400, 100, 0, 0, costUsd, 0)]);

    private async Task<ChatStatusDto> Status(bool enabled)
    {
        var result = await Handler(enabled).Handle(new GetChatStatusQuery(), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        return result.Value;
    }

    [Fact]
    public async Task Handle_WithTheChatOff_IsOff_AndDoesntReadTheMonth_EvenOverTheLimit()
    {
        ThisMonthCost(Limit * 2);

        var status = await Status(enabled: false);

        status.Should().Be(new ChatStatusDto(Enabled: false, MonthlyLimitReached: false));
        await _totals.DidNotReceive().SumAsync(Arg.Any<IReadOnlyList<DateTimeOffset>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WithTheChatOn_UnderTheLimit_IsOn_AndNotReached()
    {
        ThisMonthCost(Limit - 0.01m);

        var status = await Status(enabled: true);

        status.Should().Be(new ChatStatusDto(Enabled: true, MonthlyLimitReached: false));
        await _totals.Received(1).SumAsync(Arg.Any<IReadOnlyList<DateTimeOffset>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WithTheChatOn_AtTheLimit_IsReached()
    {
        ThisMonthCost(Limit);

        var status = await Status(enabled: true);

        status.Should().Be(new ChatStatusDto(Enabled: true, MonthlyLimitReached: true));
    }

    [Fact]
    public async Task Handle_WithTheChatOn_OverTheLimit_IsReached()
    {
        ThisMonthCost(Limit + 0.5m);

        var status = await Status(enabled: true);

        status.Should().Be(new ChatStatusDto(Enabled: true, MonthlyLimitReached: true));
    }
}
