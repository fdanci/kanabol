namespace Kanabol.Application.Features.Chat;

/// <summary>
/// The chat that answers from what the search finds (SPEC section 20.6): off unless Chat:Enabled is true, and then
/// checked at start, so a machine without the model's key still starts. On, it needs the vectorization on as
/// well, because without it there is nothing to search, at least one model in Chat:Models, each with its effort and
/// four prices, its prompt cache's included (sections 23.3 and 25.1), and the monthly limit (section 23.5).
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
    /// The chat models the server offers, in the order the pages show them (SPEC section 25.1), as they were bound:
    /// compose's slots left out of .env are here too, as items with every value empty. AvailableModels leaves them out.
    /// </summary>
    public List<ChatModelOptions> Models { get; set; } = [];

    /// <summary>
    /// The most the calls to the models may cost in a calendar month, in dollars, for the whole application (SPEC
    /// section 23.5): the chat's, whatever its model, and the embedding model's. Once a month's calls reach it, the chat
    /// stops until the next month, and the vectorization and the search go on. No default: the one who turns the chat
    /// on says how much it may spend.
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

    /// <summary>The models the server offers, in the configuration's order, without compose's empty slots.</summary>
    public IReadOnlyList<ChatModelOptions> AvailableModels => [.. Models.Where(model => !model.IsEmpty)];

    /// <summary>
    /// The default model until the Admin chooses one in the settings, and while the one chosen isn't in the list (SPEC
    /// section 25.2): the first. Read only with the chat on, when the list was checked at start.
    /// </summary>
    public ChatModelOptions FirstModel() => AvailableModels[0];

    /// <summary>
    /// The model of the list with this id, exactly as the configuration writes it, or null when the list has none: an
    /// id saved before the model left the configuration (SPEC sections 25.2 and 25.4).
    /// </summary>
    public ChatModelOptions? Find(string? id) =>
        string.IsNullOrEmpty(id) ? null : AvailableModels.FirstOrDefault(model => string.Equals(model.Id, id, StringComparison.Ordinal));
}
