using Kanabol.Domain.Search;

namespace Kanabol.Domain.Tests.Search;

/// <summary>
/// One call to the embedding model (SPEC sections 19.5 and 23.3): it keeps why it was made, the model, how many
/// texts, the tokens and the cost, and refuses an empty model, a call with no text, a negative count of tokens or
/// a negative cost.
/// </summary>
public sealed class EmbeddingCallTests
{
    private static readonly DateTimeOffset _now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_KeepsWhyTheModelHowManyTextsTheTokensAndTheCost()
    {
        var call = new EmbeddingCall(EmbeddingPurpose.Vectorization, "text-embedding-3-small", 64, 2310, 0.00005775m, _now);

        call.Should().BeEquivalentTo(new
        {
            Purpose = EmbeddingPurpose.Vectorization,
            Model = "text-embedding-3-small",
            TextCount = 64,
            Tokens = 2310,
            CostUsd = (decimal?)0.00005775m,
            CalledAt = _now,
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Create_WithoutAModel_Throws(string model)
    {
        var create = () => new EmbeddingCall(EmbeddingPurpose.Vectorization, model, 1, 12, 0m, _now);

        create.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_WithNoText_Throws(int textCount)
    {
        var create = () => new EmbeddingCall(EmbeddingPurpose.Vectorization, "model", textCount, 12, 0m, _now);

        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Create_WithANegativeCountOfTokens_Throws()
    {
        var create = () => new EmbeddingCall(EmbeddingPurpose.Vectorization, "model", 1, -1, 0m, _now);

        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Create_WithANegativeCost_Throws()
    {
        var create = () => new EmbeddingCall(EmbeddingPurpose.Vectorization, "model", 1, 12, -0.0000001m, _now);

        create.Should().Throw<ArgumentOutOfRangeException>();
    }
}
