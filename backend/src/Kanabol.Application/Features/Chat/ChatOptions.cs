using Kanabol.Domain.Common;

namespace Kanabol.Application.Features.Chat;

/// <summary>
/// The chat that answers from what the search finds (SPEC section 20.6): off unless Chat:Enabled is true, and then
/// checked at start, so a machine without the model's key still starts. On, it needs the vectorization on as
/// well, because without it there is nothing to search, the model's four prices, its prompt cache's included
/// (section 23.3), and the monthly limit (section 23.5).
/// Chat__Enabled=true and the rest come from .env in compose; the provider's settings are in Chat:Anthropic. A
/// message names the setting, never its value, so a key can't end up in a log.
/// </summary>
public sealed class ChatOptions
{
    public const string SectionName = "Chat";

    public const int MaximumToolRounds = 20;

    public const int MinimumAnswerTokens = 256;

    public const int MaximumAnswerTokens = 16000;

    public static readonly TimeSpan MinimumTimeout = TimeSpan.FromSeconds(5);

    /// <summary>A person waits for the answer with the page open, so a longer wait helps nobody.</summary>
    public static readonly TimeSpan MaximumTimeout = TimeSpan.FromMinutes(5);

    public bool Enabled { get; set; }

    /// <summary>
    /// The id of the chat model, such as claude-opus-5-5, written next to each call's tokens. No default: the
    /// model sets the price, so the one who turns the chat on names it.
    /// </summary>
    public string Model { get; set; } = "";

    /// <summary>
    /// What a million tokens the model reads outside the provider's prompt cache cost, in dollars, from the
    /// provider's price page: 4 for claude-opus-5-5. No default, as for the model: it changes with Chat:Model.
    /// </summary>
    public decimal? InputUsdPerMillionTokens { get; set; }

    /// <summary>What a million tokens the model writes cost, in dollars, its thinking included: 20 for claude-opus-5-5.</summary>
    public decimal? OutputUsdPerMillionTokens { get; set; }

    /// <summary>
    /// What a million tokens written into the provider's prompt cache cost, in dollars, for a cache that keeps them
    /// five minutes: 5 for claude-opus-5-5, more than the input price, since every later call that starts the same way
    /// reads them back for much less.
    /// </summary>
    public decimal? CacheWriteUsdPerMillionTokens { get; set; }

    /// <summary>What a million tokens read from the provider's prompt cache cost, in dollars: 0.20 for claude-opus-5-5.</summary>
    public decimal? CacheReadUsdPerMillionTokens { get; set; }

    /// <summary>
    /// The most the calls to the models may cost in a calendar month, in dollars, for the whole application (SPEC
    /// section 23.5): the chat's and the embedding model's. Once a month's calls reach it, the chat stops until the
    /// next month, and the vectorization and the search go on. No default: the one who turns the chat on says how
    /// much it may spend.
    /// </summary>
    public decimal? MonthlyLimitUsd { get; set; }

    /// <summary>
    /// How many times the model may ask for tools in one question. Each round sends the whole conversation
    /// again, so this bounds the cost as well.
    /// </summary>
    public int MaxToolRounds { get; set; } = 5;

    /// <summary>The most tokens one answer of the model may have, its thinking included.</summary>
    public int MaxAnswerTokens { get; set; } = 4096;

    /// <summary>How long one call to the model may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// What one call costs at today's prices, in dollars: each kind of token at its own price, the ones read at the
    /// input price, the ones written, the ones written into the prompt cache and the ones read from it, which never
    /// overlap (SPEC section 23.3). Read only with the chat on, when the four prices were checked at start.
    /// </summary>
    public decimal CostOf(int inputTokens, int outputTokens, int cacheWriteTokens, int cacheReadTokens) =>
        TokenPrice.Cost(inputTokens, InputUsdPerMillionTokens!.Value)
        + TokenPrice.Cost(outputTokens, OutputUsdPerMillionTokens!.Value)
        + TokenPrice.Cost(cacheWriteTokens, CacheWriteUsdPerMillionTokens!.Value)
        + TokenPrice.Cost(cacheReadTokens, CacheReadUsdPerMillionTokens!.Value);
}
