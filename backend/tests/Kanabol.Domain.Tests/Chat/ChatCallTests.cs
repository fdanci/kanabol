using Kanabol.Domain.Chat;

namespace Kanabol.Domain.Tests.Chat;

/// <summary>SPEC section 20.7: a chat call keeps the model that answered and the tokens read and written, apart; no text.</summary>
public sealed class ChatCallTests
{
    private static readonly DateTimeOffset _now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void New_KeepsTheModelTheTokensAndTheMoment()
    {
        var call = new ChatCall("claude-opus-5-5", 1126, 333, _now);

        call.Should().BeEquivalentTo(new { Model = "claude-opus-5-5", InputTokens = 1126, OutputTokens = 333, CalledAt = _now });
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void New_WithoutAModel_IsRefused(string model)
    {
        var making = () => new ChatCall(model, 1, 1, _now);

        making.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void New_WithNegativeTokens_IsRefused(int input, int output)
    {
        var making = () => new ChatCall("claude-opus-5-5", input, output, _now);

        making.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void New_WithNoTokensAtAll_IsAccepted()
    {
        var call = new ChatCall("claude-opus-5-5", 0, 0, _now);

        call.InputTokens.Should().Be(0);
    }
}
