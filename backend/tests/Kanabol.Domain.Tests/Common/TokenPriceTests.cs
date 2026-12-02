using System.Globalization;
using Kanabol.Domain.Common;

namespace Kanabol.Domain.Tests.Common;

/// <summary>
/// SPEC section 23.3: a cost is the tokens times the price of a million, in dollars, kept exact as a decimal, even
/// for one search's question, which costs under a thousandth of a cent.
/// </summary>
public sealed class TokenPriceTests
{
    [Theory]
    [InlineData(1_000_000, "4", "4")]
    [InlineData(3401, "4", "0.013604")]
    [InlineData(120, "20", "0.0024")]
    [InlineData(12, "0.025", "0.0000003")]
    [InlineData(0, "20", "0")]
    public void Cost_IsTheTokensTimesThePriceOfAMillion(int tokens, string price, string expected)
    {
        var cost = TokenPrice.Cost(tokens, decimal.Parse(price, CultureInfo.InvariantCulture));

        cost.Should().Be(decimal.Parse(expected, CultureInfo.InvariantCulture));
    }

    // A double would carry a rounding error into each call and into the month's sum.
    [Fact]
    public void Cost_OfManySmallCalls_AddsUpExactly()
    {
        var month = Enumerable.Range(0, 100_000).Sum(_ => TokenPrice.Cost(12, 0.025m));

        month.Should().Be(0.03m);
    }

    [Fact]
    public void Cost_WithNegativeTokens_IsRefused()
    {
        var costing = () => TokenPrice.Cost(-1, 4m);

        costing.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Cost_WithANegativePrice_IsRefused()
    {
        var costing = () => TokenPrice.Cost(1, -0.01m);

        costing.Should().Throw<ArgumentOutOfRangeException>();
    }
}
