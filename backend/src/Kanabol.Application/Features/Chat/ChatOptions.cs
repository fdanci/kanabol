namespace Kanabol.Application.Features.Chat;

/// <summary>
/// The chat that answers from what the search finds (SPEC section 20.6): off unless Chat:Enabled is true, and then
/// checked at start, so a machine without the model's key still starts. On, it needs the vectorization on as
/// well, because without it there is nothing to search. Chat__Enabled=true and the rest come from .env in compose;
/// the provider's settings are in Chat:Anthropic. A message names the setting, never its value, so a key can't
/// end up in a log.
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
    /// How many times the model may ask for tools in one question. Each round sends the whole conversation
    /// again, so this bounds the cost as well.
    /// </summary>
    public int MaxToolRounds { get; set; } = 5;

    /// <summary>The most tokens one answer of the model may have, its thinking included.</summary>
    public int MaxAnswerTokens { get; set; } = 4096;

    /// <summary>How long one call to the model may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(1);
}
