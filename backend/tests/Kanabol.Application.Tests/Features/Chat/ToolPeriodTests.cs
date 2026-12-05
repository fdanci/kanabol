using System.Text.Json;
using Kanabol.Application.Features.Chat.Tools;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC sections 20.3 and 21.2: the period of a tool's arguments is whole days, from and to both included, in the
/// work schedule's time zone. It starts at midnight there and ends at the midnight after its last day, so a day in
/// which the clock changes is still one day. A day written another way, or a period that ends before it starts,
/// goes back to the model with what is wrong.
/// </summary>
public sealed class ToolPeriodTests
{
    private static readonly TimeZoneInfo _bucharest = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    private static JsonElement Arguments(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private static ToolPeriod Read(string json)
    {
        ToolPeriod.TryRead(Arguments(json), out var period, out var problem).Should().BeTrue(problem);
        return period;
    }

    [Fact]
    public void TryRead_TakesBothDays_OnlyOne_OrNone()
    {
        Read("""{"from":"2026-11-10","to":"2026-11-12"}""").Should().Be(new ToolPeriod(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 12)));
        Read("""{"from":"2026-11-10"}""").Should().Be(new ToolPeriod(new DateOnly(2026, 11, 10), null));
        Read("""{"to":" 2026-11-12 "}""").Should().Be(new ToolPeriod(null, new DateOnly(2026, 11, 12)));
        Read("""{"query":"raport"}""").Should().Be(new ToolPeriod(null, null));
        Read("""{"from":"2026-11-10","to":"2026-11-10"}""").To.Should().Be(new DateOnly(2026, 11, 10), "one day is a period too");
    }

    [Theory]
    [InlineData("""{"from":"10 noiembrie"}""")]
    [InlineData("""{"from":"2026-11-10","to":"2026-11-31"}""")]
    [InlineData("""{"to":"10.11.2026"}""")]
    public void TryRead_WithADayWrittenAnotherWay_SaysHowADayIsWritten(string json)
    {
        ToolPeriod.TryRead(Arguments(json), out _, out var problem).Should().BeFalse();

        problem.Should().Contain("AAAA-LL-ZZ");
    }

    [Fact]
    public void TryRead_WithAPeriodThatEndsBeforeItStarts_SaysSo()
    {
        ToolPeriod.TryRead(Arguments("""{"from":"2026-11-10","to":"2026-11-09"}"""), out _, out var problem).Should().BeFalse();

        problem.Should().Contain("to e înaintea lui from");
    }

    [Fact]
    public void StartAndEnd_AreTheMidnightsOfTheZone_WithTheLastDayIncluded()
    {
        var period = Read("""{"from":"2026-11-10","to":"2026-11-12"}""");

        period.Start(_bucharest).Should().Be(new DateTimeOffset(2026, 11, 10, 0, 0, 0, TimeSpan.FromHours(2)));
        period.End(_bucharest).Should().Be(new DateTimeOffset(2026, 11, 13, 0, 0, 0, TimeSpan.FromHours(2)));
        period.Start(_bucharest)!.Value.Offset.Should().Be(TimeSpan.FromHours(2), "the reports step their weeks on the clock the period came with");
    }

    [Theory]
    [InlineData("2026-11-10", 24)]
    [InlineData("2026-03-29", 23)]
    [InlineData("2026-10-25", 25)]
    public void ADay_IsAsLongAsItIsInTheZone_AlsoWhenTheClockChanges(string day, int hours)
    {
        var period = Read($$"""{"from":"{{day}}","to":"{{day}}"}""");

        (period.End(_bucharest) - period.Start(_bucharest)).Should().Be(TimeSpan.FromHours(hours));
    }

    [Fact]
    public void StartAndEnd_WithoutADay_AreNotThere()
    {
        var open = Read("{}");

        open.Start(_bucharest).Should().BeNull();
        open.End(_bucharest).Should().BeNull();
    }

    [Theory]
    [InlineData("{}", "2026-11-02", "2026-12-01", "neither day: the last 30, today included")]
    [InlineData("""{"from":"2026-11-10"}""", "2026-11-10", "2026-12-01", "the first day alone: up to today")]
    [InlineData("""{"from":"2026-12-24"}""", "2026-12-24", "2026-12-24", "a first day still to come: that one day")]
    [InlineData("""{"to":"2026-10-31"}""", "2026-10-02", "2026-10-31", "the last day alone: the 30 that end on it")]
    [InlineData("""{"from":"2026-01-01","to":"2026-03-31"}""", "2026-01-01", "2026-03-31", "both days: as they are")]
    public void Whole_FillsInTheDaysThePeriodLacks(string json, string from, string to, string because)
    {
        var whole = Read(json).Whole(today: new DateOnly(2026, 12, 1), days: 30);

        whole.Should().Be(new ToolPeriod(DateOnly.ParseExact(from, ToolPeriod.DayFormat), DateOnly.ParseExact(to, ToolPeriod.DayFormat)), because);
    }

    [Fact]
    public void Day_IsTheDayInTheZone_NotInUtc()
    {
        var lateEvening = new DateTimeOffset(2026, 11, 10, 22, 30, 0, TimeSpan.Zero);

        ToolPeriod.Day(lateEvening, _bucharest).Should().Be("2026-11-11", "at 22:30 UTC it is already past midnight in Bucharest");
        ToolPeriod.Written(new DateOnly(2026, 3, 9)).Should().Be("2026-03-09");
    }
}
