namespace Kanabol.Infrastructure.Configuration;

/// <summary>
/// The Claude API that runs the chat model (SPEC section 20.6), needed only when Chat:Enabled is true. In dev the
/// key is a user secret, in Docker Chat__Anthropic__ApiKey from .env. Never in git.
/// </summary>
public sealed class AnthropicChatOptions
{
    public const string SectionName = "Chat:Anthropic";

    /// <summary>The API's address. Another one only for a stand-in on this machine, as the checks run.</summary>
    public string Endpoint { get; set; } = "https://api.anthropic.com/";

    public string ApiKey { get; set; } = "";
}
