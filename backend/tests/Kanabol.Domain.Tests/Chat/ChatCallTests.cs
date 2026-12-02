using Kanabol.Domain.Chat;

namespace Kanabol.Domain.Tests.Chat;

/// <summary>
/// SPEC sections 20.7 and 23.3: a chat call keeps the model that answered, the tokens read and written, apart, and
/// what it cost; no text.
/// </summary>
public sealed class ChatCallTests
{
    private static readonly DateTimeOffset _now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void New_KeepsTheModelTheTokensTheCostAndTheMoment()
    {
        var call = new ChatCall("claude-opus-5-5", 1126, 333, 0.011164m, _now);

        call.Should().BeEquivalentTo(new
        {
            Model = "claude-opus-5-5",
            InputTokens = 1126,
            OutputTokens = 333,
            CostUsd = (decimal?)0.011164m,
            CalledAt = _now,
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void New_WithoutAModel_IsRefused(string model)
    {
        var making = () => new ChatCall(model, 1, 1, 0m, _now);

        making.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void New_WithNegativeTokens_IsRefused(int input, int output)
    {
        var making = () => new ChatCall("claude-opus-5-5", input, output, 0m, _now);

        making.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void New_WithANegativeCost_IsRefused()
    {
        var making = () => new ChatCall("claude-opus-5-5", 1, 1, -0.000001m, _now);

        making.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void New_WithNoTokensAtAll_IsAccepted()
    {
        var call = new ChatCall("claude-opus-5-5", 0, 0, 0m, _now);

        call.InputTokens.Should().Be(0);
        call.CostUsd.Should().Be(0m);
    }
}
