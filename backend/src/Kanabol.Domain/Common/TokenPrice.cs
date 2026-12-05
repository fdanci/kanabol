namespace Kanabol.Domain.Common;

/// <summary>
/// What a model's tokens cost (SPEC section 23.3), at a price in dollars per million tokens, the way the providers
/// give it. The cost is a decimal, kept exact: a search's question costs under a thousandth of a cent, which a
/// double would round, and a month's sum adds thousands of them.
/// </summary>
public static class TokenPrice
{
    public const decimal TokensPerPrice = 1_000_000m;

    /// <summary>The dollars the tokens cost at the price.</summary>
    public static decimal Cost(int tokens, decimal usdPerMillionTokens)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tokens);
        ArgumentOutOfRangeException.ThrowIfNegative(usdPerMillionTokens);

        return tokens * usdPerMillionTokens / TokensPerPrice;
    }
}
