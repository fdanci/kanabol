using Kanabol.Application.Features.Chat.Tools;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 27.3: the estimate's percentiles are interpolated between the two ranks around them, so the median
/// of an even count is the mean of the two in the middle, as the reports' median is.
/// </summary>
public sealed class PercentilesTests
{
    [Theory]
    [InlineData(0.5, 5)]
    [InlineData(0.25, 3.5)]
    [InlineData(0.75, 6.5)]
    [InlineData(0, 2)]
    [InlineData(1, 8)]
    public void Of_InterpolatesBetweenTheRanksAroundTheShare_InAnyOrder(double share, double expected)
    {
        Percentiles.Of([8, 2, 6, 4], share).Should().Be(expected);
    }

    [Fact]
    public void Of_AnOddCount_GivesTheMiddleOneAsTheMedian()
    {
        Percentiles.Of([3, 1, 2], 0.5).Should().Be(2);
        Percentiles.Of([7], 0.25).Should().Be(7);
    }

    [Fact]
    public void Of_NothingOrAShareOutsideZeroToOne_IsAMistakeOfTheCaller()
    {
        FluentActions.Invoking(() => Percentiles.Of([], 0.5)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => Percentiles.Of([1], 1.5)).Should().Throw<ArgumentOutOfRangeException>();
    }
}
