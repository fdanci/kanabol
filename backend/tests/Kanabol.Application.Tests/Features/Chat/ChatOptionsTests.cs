using Kanabol.Application.Features.Chat;
using Kanabol.Infrastructure;
using Kanabol.Infrastructure.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 20.6: the chat is off by default, and then nothing of it is checked, so the API starts without
/// any key. On, it needs the vectorization on, and Chat:Model, the limits of one question and Chat:Anthropic are
/// checked at start; a refusal names the setting, never its value. In compose they come as Chat__*.
/// </summary>
public sealed class ChatOptionsTests : IDisposable
{
    private const string Key = "the-secret-key-from-the-console";

    private static readonly Dictionary<string, string> _on = new()
    {
        ["Embeddings__Enabled"] = "true",
        ["Embeddings__Model"] = "text-embedding-3-small",
        ["Embeddings__Azure__Endpoint"] = "https://example.cognitiveservices.azure.com/",
        ["Embeddings__Azure__Deployment"] = "text-embedding-3-small",
        ["Embeddings__Azure__ApiKey"] = "the-other-key",
        ["Chat__Enabled"] = "true",
        ["Chat__Model"] = "claude-opus-5-5",
        ["Chat__Anthropic__ApiKey"] = Key,
    };

    private readonly string _prefix = $"KANABOL_TEST_{Guid.NewGuid():N}_";
    private readonly List<string> _set = [];
    private readonly List<ServiceProvider> _providers = [];

    public void Dispose()
    {
        _providers.ForEach(provider => provider.Dispose());
        _set.ForEach(name => Environment.SetEnvironmentVariable(name, null));
    }

    private ServiceProvider Services(Dictionary<string, string> environment)
    {
        foreach (var (name, value) in environment)
        {
            Environment.SetEnvironmentVariable(_prefix + name, value);
            _set.Add(_prefix + name);
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Host=localhost;Database=unused",
                ["Jwt:Secret"] = "only-for-these-tests-and-long-enough-to-pass",
                ["Storage:Root"] = Path.GetTempPath(),
                ["Storage:AllowedExtensions"] = "pdf",
            })
            .AddEnvironmentVariables(_prefix)
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        return provider;
    }

    private static Dictionary<string, string> On(string? without = null, Dictionary<string, string>? with = null)
    {
        var settings = new Dictionary<string, string>(_on);
        if (without is not null)
        {
            settings.Remove(without);
        }

        foreach (var (name, value) in with ?? [])
        {
            settings[name] = value;
        }

        return settings;
    }

    private static ChatOptions Chat(ServiceProvider services) => services.GetRequiredService<IOptions<ChatOptions>>().Value;

    private static AnthropicChatOptions Anthropic(ServiceProvider services) => services.GetRequiredService<IOptions<AnthropicChatOptions>>().Value;

    [Fact]
    public void WithoutSettings_TheChatIsOff_AndNothingIsChecked()
    {
        var services = Services([]);

        var chat = Chat(services);
        var anthropic = Anthropic(services);

        chat.Should().BeEquivalentTo(new { Enabled = false, Model = "", MaxToolRounds = 5, MaxAnswerTokens = 4096, Timeout = TimeSpan.FromMinutes(1) });
        anthropic.Should().BeEquivalentTo(new { Endpoint = "https://api.anthropic.com/", ApiKey = "" });
    }

    [Fact]
    public void Off_WithSettingsOutOfRange_StillStarts()
    {
        var services = Services(new()
        {
            ["Chat__Enabled"] = "false",
            ["Chat__MaxToolRounds"] = "0",
            ["Chat__MaxAnswerTokens"] = "1",
            ["Chat__Timeout"] = "00:00:01",
            ["Chat__Anthropic__Endpoint"] = "not an address",
        });

        var reading = () => (Chat(services), Anthropic(services));

        reading.Should().NotThrow();
    }

    [Fact]
    public void On_FromTheEnvironment_TakesEveryValue()
    {
        var services = Services(On(with: new()
        {
            ["Chat__MaxToolRounds"] = "3",
            ["Chat__MaxAnswerTokens"] = "2000",
            ["Chat__Timeout"] = "00:00:30",
        }));

        Chat(services).Should().BeEquivalentTo(new { Enabled = true, Model = "claude-opus-5-5", MaxToolRounds = 3, MaxAnswerTokens = 2000, Timeout = TimeSpan.FromSeconds(30) });
        Anthropic(services).Should().BeEquivalentTo(new { Endpoint = "https://api.anthropic.com/", ApiKey = Key });
    }

    [Fact]
    public void On_WithTheVectorizationOff_StopsTheStart_SayingWhy()
    {
        var services = Services(On(with: new() { ["Embeddings__Enabled"] = "false" }));

        var reading = () => Chat(services);

        reading.Should().Throw<OptionsValidationException>().WithMessage("*Embeddings:Enabled must be true when Chat:Enabled is true*");
    }

    [Theory]
    [InlineData("Chat__Model", "Chat:Model is needed")]
    [InlineData("Chat__Anthropic__ApiKey", "Chat:Anthropic:ApiKey is needed")]
    public void On_WithoutOneValue_StopsTheStart_NamingIt(string missing, string message)
    {
        var services = Services(On(without: missing));

        var reading = () => (Chat(services), Anthropic(services));

        reading.Should().Throw<OptionsValidationException>().WithMessage($"*{message}*");
    }

    [Theory]
    [InlineData("http://api.example.com/")]
    [InlineData("api.example.com")]
    [InlineData("http://10.0.0.10:5296/")]
    public void On_WithAnEndpointThatIsntHttps_StopsTheStart_WithoutPrintingAnyValue(string endpoint)
    {
        var services = Services(On(with: new() { ["Chat__Anthropic__Endpoint"] = endpoint }));

        var reading = () => Anthropic(services);

        var refusal = reading.Should().Throw<OptionsValidationException>().Which.Message;
        refusal.Should().Contain("Chat:Anthropic:Endpoint").And.Contain("https");
        refusal.Should().NotContain(endpoint).And.NotContain(Key);
    }

    // The key in clear text, but only to this machine: a stand-in for the provider, as the checks of the group run.
    [Theory]
    [InlineData("http://127.0.0.1:5297/")]
    [InlineData("http://localhost:8080/")]
    public void On_WithAnHttpEndpointOnThisMachine_Starts(string endpoint)
    {
        var services = Services(On(with: new() { ["Chat__Anthropic__Endpoint"] = endpoint }));

        Anthropic(services).Endpoint.Should().Be(endpoint);
    }

    [Theory]
    [InlineData("Chat__MaxToolRounds", "0", "Chat:MaxToolRounds must be between 1 and 20")]
    [InlineData("Chat__MaxToolRounds", "21", "Chat:MaxToolRounds must be between 1 and 20")]
    [InlineData("Chat__MaxAnswerTokens", "255", "Chat:MaxAnswerTokens must be between 256 and 16000")]
    [InlineData("Chat__MaxAnswerTokens", "16001", "Chat:MaxAnswerTokens must be between 256 and 16000")]
    [InlineData("Chat__Timeout", "00:00:04", "Chat:Timeout must be between 00:00:05 and 00:05:00")]
    [InlineData("Chat__Timeout", "00:05:01", "Chat:Timeout must be between 00:00:05 and 00:05:00")]
    public void On_WithALimitOutOfRange_StopsTheStart(string setting, string value, string message)
    {
        var services = Services(On(with: new() { [setting] = value }));

        var reading = () => Chat(services);

        reading.Should().Throw<OptionsValidationException>().WithMessage($"*{message}*");
    }

    [Theory]
    [InlineData("1", "256", "00:00:05")]
    [InlineData("20", "16000", "00:05:00")]
    public void On_WithTheLimitsAtTheEdges_IsAccepted(string rounds, string tokens, string timeout)
    {
        var services = Services(On(with: new()
        {
            ["Chat__MaxToolRounds"] = rounds,
            ["Chat__MaxAnswerTokens"] = tokens,
            ["Chat__Timeout"] = timeout,
        }));

        var reading = () => Chat(services);

        reading.Should().NotThrow();
    }
}
