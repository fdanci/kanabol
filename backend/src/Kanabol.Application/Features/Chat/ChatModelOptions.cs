using Kanabol.Domain.Common;

namespace Kanabol.Application.Features.Chat;

/// <summary>
/// One chat model the server offers, an item of Chat:Models (SPEC section 25.1): the provider's id, the name the
/// pages show, the effort it's asked with, and its four prices, in dollars per million tokens, from the provider's
/// price page. No defaults: a new model needs its own prices, and its effort said, since the provider's default
/// differs from one model to another. In compose each comes from a slot of .env, CHAT_MODEL_1_* for the first; a
/// slot left empty binds as an item with every value empty, which is no model.
/// </summary>
public sealed class ChatModelOptions
{
    /// <summary>The efforts the provider takes, from the least thinking to the most (SPEC section 25.3).</summary>
    public static readonly IReadOnlyList<string> Efforts = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>The provider's id of the model, such as claude-sonnet-5-5.</summary>
    public string Id { get; set; } = "";

    /// <summary>The name the pages show, such as Sonnet 5.5, without "Claude" before it.</summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// How much the model thinks before it answers, one of Efforts, sent with every call: medium is the provider's
    /// default for claude-opus-5-5 and claude-haiku-5-5, high for claude-sonnet-5-5.
    /// </summary>
    public string Effort { get; set; } = "";

    /// <summary>What a million tokens the model reads outside the provider's prompt cache cost: 4 for claude-opus-5-5.</summary>
    public decimal? InputUsdPerMillionTokens { get; set; }

    /// <summary>What a million tokens the model writes cost, its thinking included: 20 for claude-opus-5-5.</summary>
    public decimal? OutputUsdPerMillionTokens { get; set; }

    /// <summary>
    /// What a million tokens written into the provider's prompt cache for five minutes cost: 5 for claude-opus-5-5, more
    /// than the input price, since every later call that starts the same way reads them back for much less.
    /// </summary>
    public decimal? CacheWriteUsdPerMillionTokens { get; set; }

    /// <summary>What a million tokens read from the provider's prompt cache cost: 0.20 for claude-opus-5-5.</summary>
    public decimal? CacheReadUsdPerMillionTokens { get; set; }

    /// <summary>A slot of compose left out of .env: every value empty, so it isn't a model.</summary>
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Id)
        && string.IsNullOrWhiteSpace(Name)
        && string.IsNullOrWhiteSpace(Effort)
        && InputUsdPerMillionTokens is null
        && OutputUsdPerMillionTokens is null
        && CacheWriteUsdPerMillionTokens is null
        && CacheReadUsdPerMillionTokens is null;

    /// <summary>
    /// What one call to this model costs at today's prices, in dollars: each kind of token at its own price, the ones
    /// read at the input price, the ones written, the ones written into the prompt cache and the ones read from it,
    /// which never overlap (SPEC section 23.3). Read only with the chat on, when the four prices were checked at start.
    /// </summary>
    public decimal CostOf(int inputTokens, int outputTokens, int cacheWriteTokens, int cacheReadTokens) =>
        TokenPrice.Cost(inputTokens, InputUsdPerMillionTokens!.Value)
        + TokenPrice.Cost(outputTokens, OutputUsdPerMillionTokens!.Value)
        + TokenPrice.Cost(cacheWriteTokens, CacheWriteUsdPerMillionTokens!.Value)
        + TokenPrice.Cost(cacheReadTokens, CacheReadUsdPerMillionTokens!.Value);
}
