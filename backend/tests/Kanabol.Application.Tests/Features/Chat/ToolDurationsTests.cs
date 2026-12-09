using Kanabol.Application.Features.Chat.Tools;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 21.8: a tool writes durations and shares for the model in words, rounded as the Reports page rounds
/// them (frontend, features/reports/durations.ts and reports-page.ts), so the answer quotes what the page shows.
/// Time on the calendar goes in days from a day up; time worked goes in the schedule's hours, never in days.
/// </summary>
public sealed class ToolDurationsTests
{
    private const long Minute = 60;
    private const long Hour = 60 * Minute;
    private const long Day = 24 * Hour;

    [Theory]
    [InlineData(0, "0 min")]
    [InlineData((34 * Minute) + 29, "34 min")]
    [InlineData((35 * Minute) + 30, "36 min")]
    [InlineData(Hour, "1 h")]
    [InlineData((5 * Hour) + (20 * Minute), "5 h 20 min")]
    [InlineData(Day - 20, "1 zi")]
    [InlineData(Day, "1 zi")]
    [InlineData((2 * Day) + (4 * Hour) + (10 * Minute), "2 zile 4 h")]
    [InlineData(19 * Day, "19 zile")]
    [InlineData(20 * Day, "20 de zile")]
    [InlineData((101 * Day) + Hour, "101 zile 1 h")]
    [InlineData(120 * Day, "120 de zile")]
    public void Elapsed_WritesTimeOnTheCalendar_InDaysFromADayUp(long seconds, string written)
    {
        ToolDurations.Elapsed(seconds).Should().Be(written);
    }

    [Fact]
    public void Elapsed_WithNothingToMeasure_IsNotThere()
    {
        ToolDurations.Elapsed(null).Should().BeNull();
    }

    [Theory]
    [InlineData(0, "0 min")]
    [InlineData(35 * Minute, "35 min")]
    [InlineData((2 * Hour) + (30 * Minute), "2 h 30 min")]
    [InlineData(40 * Hour, "40 h")]
    [InlineData((50 * Hour) + (30 * Minute), "50 h 30 min")]
    public void Worked_WritesTheSchedulesHours_NeverDays(long seconds, string written)
    {
        ToolDurations.Worked(seconds).Should().Be(written);
    }

    [Fact]
    public void Share_IsAWholePercent_OrNothing()
    {
        ToolDurations.Share(0.75).Should().Be("75 %");
        ToolDurations.Share(2 / 3d).Should().Be("67 %");
        ToolDurations.Share(0).Should().Be("0 %");
        ToolDurations.Share(null).Should().BeNull();
    }

    [Theory]
    [InlineData(12 * Hour, (9 * Hour) + (30 * Minute), "-21 %")]
    [InlineData(2 * Hour, 4 * Hour, "+100 %")]
    [InlineData(Hour, Hour, "0 %")]
    [InlineData(0, Hour, null)]
    public void Deviation_IsWorkedAgainstEstimated_WithItsSign_OrNothingWithoutAnEstimate(long estimated, long worked, string? written)
    {
        ToolDurations.Deviation(estimated, worked).Should().Be(written);
    }

    [Theory]
    [InlineData(1.4, "de 1,4 ori estimarea")]
    [InlineData(1.0, "de 1,0 ori estimarea")]
    [InlineData(0.75, "de 0,8 ori estimarea")]
    [InlineData(2.04, "de 2,0 ori estimarea")]
    [InlineData(12.25, "de 12,3 ori estimarea")]
    public void Times_IsWorkedAgainstEstimated_AsAMultiple_WithOneDecimalAndAComma(double ratio, string written)
    {
        // SPEC section 27.3: the estimate's ratio, rounded as the page rounds, a half up.
        ToolDurations.Times(ratio).Should().Be(written);
    }
}
