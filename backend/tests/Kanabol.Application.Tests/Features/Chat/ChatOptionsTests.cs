using Kanabol.Application.Features.Chat;
using Kanabol.Infrastructure;
using Kanabol.Infrastructure.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC sections 20.6, 23.3, 23.5 and 25.1: the chat is off by default, and then nothing of it is checked, so the API
/// starts without any key. On, it needs the vectorization on, at least one model in Chat:Models, each with its id, its
/// name, its effort and its four prices, the prompt cache's included, the monthly limit, the limits of one question and
/// Chat:Anthropic, all checked at start; a refusal names the setting, with its place in the list, never its value.
/// In compose they come as Chat__*, each model from a slot of .env; a slot left empty is no model.
/// </summary>
public sealed class ChatOptionsTests : IDisposable
{
    private const string Key = "the-secret-key-from-the-console";

    // Every value of an item of Chat:Models.
    private static readonly string[] _values =
    [
        "Id",
        "Name",
        "Effort",
        "InputUsdPerMillionTokens",
        "OutputUsdPerMillionTokens",
        "CacheWriteUsdPerMillionTokens",
        "CacheReadUsdPerMillionTokens",
    ];

    private static readonly Dictionary<string, string> _on = new()
    {
        ["Embeddings__Enabled"] = "true",
        ["Embeddings__Model"] = "text-embedding-3-small",
        ["Embeddings__UsdPerMillionTokens"] = "0.025",
        ["Embeddings__Azure__Endpoint"] = "https://example.cognitiveservices.azure.com/",
        ["Embeddings__Azure__Deployment"] = "text-embedding-3-small",
        ["Embeddings__Azure__ApiKey"] = "the-other-key",
        ["Chat__Enabled"] = "true",
        ["Chat__Models__0__Id"] = "claude-opus-5-5",
        ["Chat__Models__0__Name"] = "Opus 5.5",
        ["Chat__Models__0__Effort"] = "medium",
        ["Chat__Models__0__InputUsdPerMillionTokens"] = "4",
        ["Chat__Models__0__OutputUsdPerMillionTokens"] = "20",
        ["Chat__Models__0__CacheWriteUsdPerMillionTokens"] = "5",
        ["Chat__Models__0__CacheReadUsdPerMillionTokens"] = "0.2",
        ["Chat__MonthlyLimitUsd"] = "50",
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

    // Windows drops an environment variable set to an empty value, so the empty ones a test needs come in "settings".
    private ServiceProvider Services(Dictionary<string, string> environment, Dictionary<string, string?>? settings = null)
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
            .AddInMemoryCollection(settings ?? [])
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

    private static Dictionary<string, string> Slot(int place, string id, string name, string effort, params string[] prices) =>
        new()
        {
            [$"Chat__Models__{place}__Id"] = id,
            [$"Chat__Models__{place}__Name"] = name,
            [$"Chat__Models__{place}__Effort"] = effort,
            [$"Chat__Models__{place}__InputUsdPerMillionTokens"] = prices[0],
            [$"Chat__Models__{place}__OutputUsdPerMillionTokens"] = prices[1],
            [$"Chat__Models__{place}__CacheWriteUsdPerMillionTokens"] = prices[2],
            [$"Chat__Models__{place}__CacheReadUsdPerMillionTokens"] = prices[3],
        };

    private static Dictionary<string, string> Merged(params Dictionary<string, string>[] parts) =>
        parts.SelectMany(part => part).ToDictionary(setting => setting.Key, setting => setting.Value);

    // A slot of compose left out of .env: every value of the model comes, empty.
    private static Dictionary<string, string?> EmptySlots(params int[] places) =>
        places
            .SelectMany(place => _values.Select(value => $"Chat:Models:{place}:{value}"))
            .ToDictionary(setting => setting, _ => (string?)"");

    private static ChatOptions Chat(ServiceProvider services) => services.GetRequiredService<IOptions<ChatOptions>>().Value;

    private static AnthropicChatOptions Anthropic(ServiceProvider services) => services.GetRequiredService<IOptions<AnthropicChatOptions>>().Value;

    [Fact]
    public void WithoutSettings_TheChatIsOff_AndNothingIsChecked()
    {
        var services = Services([]);

        var chat = Chat(services);
        var anthropic = Anthropic(services);

        chat.Should().BeEquivalentTo(new
        {
            Enabled = false,
            MonthlyLimitUsd = (decimal?)null,
            MaxToolRounds = 5,
            MaxAnswerTokens = 4096,
            Timeout = TimeSpan.FromMinutes(1),
        });
        chat.Models.Should().BeEmpty();
        anthropic.Should().BeEquivalentTo(new { Endpoint = "https://api.anthropic.com/", ApiKey = "" });
    }

    [Fact]
    public void Off_WithSettingsOutOfRange_StillStarts()
    {
        var services = Services(new()
        {
            ["Chat__Enabled"] = "false",
            ["Chat__Models__0__Id"] = "claude-opus-5-5",
            ["Chat__Models__0__Effort"] = "as much as it likes",
            ["Chat__Models__0__InputUsdPerMillionTokens"] = "0",
            ["Chat__Models__0__OutputUsdPerMillionTokens"] = "-1",
            ["Chat__Models__1__Id"] = "claude-opus-5-5",
            ["Chat__MonthlyLimitUsd"] = "0",
            ["Chat__MaxToolRounds"] = "0",
            ["Chat__MaxAnswerTokens"] = "1",
            ["Chat__Timeout"] = "00:00:01",
            ["Chat__Anthropic__Endpoint"] = "not an address",
        });

        var reading = () => (Chat(services), Anthropic(services));

        reading.Should().NotThrow();
    }

    [Fact]
    public void On_FromTheEnvironment_TakesEveryValue_AndTheModelsInTheirOrder()
    {
        var services = Services(On(with: Merged(
            Slot(0, "claude-haiku-5-5", "Haiku 5.5", "medium", "0.1", "0.5", "0.125", "0.01"),
            Slot(1, "claude-sonnet-5-5", "Sonnet 5.5", "high", "2", "10", "2.5", "0.1"),
            Slot(2, "claude-opus-5-5", "Opus 5.5", "xhigh", "4", "20", "5", "0.2"),
            new()
            {
                ["Chat__MonthlyLimitUsd"] = "12.5",
                ["Chat__MaxToolRounds"] = "3",
                ["Chat__MaxAnswerTokens"] = "2000",
                ["Chat__Timeout"] = "00:00:30",
            })));

        var chat = Chat(services);

        chat.Should().BeEquivalentTo(new
        {
            Enabled = true,
            MonthlyLimitUsd = (decimal?)12.5m,
            MaxToolRounds = 3,
            MaxAnswerTokens = 2000,
            Timeout = TimeSpan.FromSeconds(30),
        });
        chat.AvailableModels.Should().BeEquivalentTo(
            [
                new ChatModelOptions
                {
                    Id = "claude-haiku-5-5", Name = "Haiku 5.5", Effort = "medium",
                    InputUsdPerMillionTokens = 0.1m, OutputUsdPerMillionTokens = 0.5m,
                    CacheWriteUsdPerMillionTokens = 0.125m, CacheReadUsdPerMillionTokens = 0.01m,
                },
                new ChatModelOptions
                {
                    Id = "claude-sonnet-5-5", Name = "Sonnet 5.5", Effort = "high",
                    InputUsdPerMillionTokens = 2m, OutputUsdPerMillionTokens = 10m,
                    CacheWriteUsdPerMillionTokens = 2.5m, CacheReadUsdPerMillionTokens = 0.1m,
                },
                new ChatModelOptions
                {
                    Id = "claude-opus-5-5", Name = "Opus 5.5", Effort = "xhigh",
                    InputUsdPerMillionTokens = 4m, OutputUsdPerMillionTokens = 20m,
                    CacheWriteUsdPerMillionTokens = 5m, CacheReadUsdPerMillionTokens = 0.2m,
                },
            ],
            options => options.WithStrictOrdering());
        chat.FirstModel().Id.Should().Be("claude-haiku-5-5", "the first in the list is the default until one is chosen (SPEC section 25.2)");
        Anthropic(services).Should().BeEquivalentTo(new { Endpoint = "https://api.anthropic.com/", ApiKey = Key });
    }

    // Compose passes the slots left out of .env as empty values. They read as no model: off, the API starts.
    [Fact]
    public void Off_WithEverySlotEmpty_AsComposePassesThem_Starts()
    {
        var services = Services([], new(EmptySlots(0, 1, 2)) { ["Chat:MonthlyLimitUsd"] = "" });

        var chat = Chat(services);

        chat.Models.Should().HaveCount(3).And.OnlyContain(model => model.IsEmpty);
        chat.AvailableModels.Should().BeEmpty();
        chat.MonthlyLimitUsd.Should().BeNull();
    }

    // On, the empty slots after the first model aren't models, and nothing of them is checked.
    [Fact]
    public void On_WithTheOtherSlotsEmpty_AsComposePassesThem_OffersTheFilledOneOnly()
    {
        var services = Services(On(), EmptySlots(1, 2));

        var chat = Chat(services);

        chat.AvailableModels.Should().ContainSingle().Which.Id.Should().Be("claude-opus-5-5");
    }

    // A slot may be empty between two models: the list keeps the configuration's order without it.
    [Fact]
    public void On_WithAnEmptySlotBetweenTwoModels_OffersBothInTheirOrder()
    {
        var services = Services(On(with: Slot(2, "claude-haiku-5-5", "Haiku 5.5", "medium", "0.1", "0.5", "0.125", "0.01")), EmptySlots(1));

        Chat(services).AvailableModels.Select(model => model.Id).Should().Equal("claude-opus-5-5", "claude-haiku-5-5");
    }

    [Fact]
    public void On_WithEverySlotEmpty_StopsTheStart_SayingAModelIsNeeded()
    {
        var withoutModels = On();
        foreach (var setting in withoutModels.Keys.Where(setting => setting.StartsWith("Chat__Models__", StringComparison.Ordinal)).ToList())
        {
            withoutModels.Remove(setting);
        }

        var services = Services(withoutModels, EmptySlots(0, 1, 2));

        var reading = () => Chat(services);

        reading.Should().Throw<OptionsValidationException>()
            .WithMessage("*Chat:Models needs at least one model when Chat:Enabled is true*CHAT_MODEL_1_* in .env*");
    }

    // A slot filled by half is a mistake, not a model left out: it stops the start, naming every value it lacks.
    [Fact]
    public void On_WithASlotFilledByHalf_StopsTheStart_NamingEachValueItLacks()
    {
        var services = Services(On(with: new() { ["Chat__Models__1__Id"] = "claude-sonnet-5-5", ["Chat__Models__1__InputUsdPerMillionTokens"] = "2" }));

        var reading = () => Chat(services);

        var refusal = reading.Should().Throw<OptionsValidationException>().Which;
        refusal.Failures.Should().BeEquivalentTo(
            "Chat:Models:1:Name is needed when Chat:Enabled is true: the name the pages show, such as Sonnet 5.5.",
            "Chat:Models:1:Effort must be one of low, medium, high, xhigh, max when Chat:Enabled is true.",
            "Chat:Models:1:OutputUsdPerMillionTokens is needed when Chat:Enabled is true, above 0: what a million tokens the model writes cost, in dollars, from the provider's price page.",
            "Chat:Models:1:CacheWriteUsdPerMillionTokens is needed when Chat:Enabled is true, above 0: what a million tokens written into the model's prompt cache for five minutes cost, in dollars, from the provider's price page.",
            "Chat:Models:1:CacheReadUsdPerMillionTokens is needed when Chat:Enabled is true, above 0: what a million tokens read from the model's prompt cache cost, in dollars, from the provider's price page.");
    }

    [Theory]
    [InlineData("Id", "Chat:Models:0:Id is needed")]
    [InlineData("Name", "Chat:Models:0:Name is needed")]
    [InlineData("Effort", "Chat:Models:0:Effort must be one of")]
    [InlineData("InputUsdPerMillionTokens", "Chat:Models:0:InputUsdPerMillionTokens is needed")]
    [InlineData("OutputUsdPerMillionTokens", "Chat:Models:0:OutputUsdPerMillionTokens is needed")]
    [InlineData("CacheWriteUsdPerMillionTokens", "Chat:Models:0:CacheWriteUsdPerMillionTokens is needed")]
    [InlineData("CacheReadUsdPerMillionTokens", "Chat:Models:0:CacheReadUsdPerMillionTokens is needed")]
    public void On_WithoutOneValueOfAModel_StopsTheStart_NamingIt(string missing, string message)
    {
        var services = Services(On(without: $"Chat__Models__0__{missing}"));

        var reading = () => Chat(services);

        reading.Should().Throw<OptionsValidationException>().WithMessage($"*{message}*");
    }

    // Compose passes a price left out of .env as an empty value: it reads as no price, not as an error about "".
    [Theory]
    [InlineData("InputUsdPerMillionTokens")]
    [InlineData("OutputUsdPerMillionTokens")]
    [InlineData("CacheWriteUsdPerMillionTokens")]
    [InlineData("CacheReadUsdPerMillionTokens")]
    public void On_WithAPriceEmpty_AsComposePassesIt_StopsTheStart_NamingIt(string price)
    {
        var services = Services(On(without: $"Chat__Models__0__{price}"), new() { [$"Chat:Models:0:{price}"] = "" });

        var reading = () => Chat(services);

        reading.Should().Throw<OptionsValidationException>().WithMessage($"*Chat:Models:0:{price} is needed*");
    }

    [Theory]
    [InlineData("InputUsdPerMillionTokens", "0")]
    [InlineData("InputUsdPerMillionTokens", "-4")]
    [InlineData("OutputUsdPerMillionTokens", "0")]
    [InlineData("CacheWriteUsdPerMillionTokens", "0")]
    [InlineData("CacheReadUsdPerMillionTokens", "0")]
    [InlineData("CacheReadUsdPerMillionTokens", "-0.2")]
    public void On_WithAPriceThatIsntAboveZero_StopsTheStart_NamingIt(string price, string value)
    {
        var services = Services(On(with: new() { [$"Chat__Models__0__{price}"] = value }));

        var reading = () => Chat(services);

        reading.Should().Throw<OptionsValidationException>()
            .WithMessage($"*Chat:Models:0:{price} is needed when Chat:Enabled is true, above 0*");
    }

    [Theory]
    [InlineData("huge")]
    [InlineData("High")]
    [InlineData("auto")]
    public void On_WithAnEffortTheProviderDoesntTake_StopsTheStart_WithoutPrintingIt(string effort)
    {
        var services = Services(On(with: new() { ["Chat__Models__0__Effort"] = effort }));

        var reading = () => Chat(services);

        var refusal = reading.Should().Throw<OptionsValidationException>().Which.Message;
        refusal.Should().Contain("Chat:Models:0:Effort must be one of low, medium, high, xhigh, max when Chat:Enabled is true.");
        refusal.Should().NotContain(effort);
    }

    [Theory]
    [InlineData("low")]
    [InlineData("medium")]
    [InlineData("high")]
    [InlineData("xhigh")]
    [InlineData("max")]
    public void On_WithEachEffortTheProviderTakes_IsAccepted(string effort)
    {
        var services = Services(On(with: new() { ["Chat__Models__0__Effort"] = effort }));

        Chat(services).FirstModel().Effort.Should().Be(effort);
    }

    // Each model comes once: the costs add up the calls by id, and the pages tell the models apart by name.
    [Theory]
    [InlineData("claude-opus-5-5", "Opus 5.5 bis", "Chat:Models:1:Id is the id of a model before it in Chat:Models")]
    [InlineData("CLAUDE-OPUS-5-5", "Opus 5.5 bis", "Chat:Models:1:Id is the id of a model before it in Chat:Models")]
    [InlineData("claude-opus-5-5-bis", "Opus 5.5", "Chat:Models:1:Name is the name of a model before it in Chat:Models")]
    [InlineData("claude-opus-5-5-bis", " opus 5.5 ", "Chat:Models:1:Name is the name of a model before it in Chat:Models")]
    public void On_WithAModelTwice_StopsTheStart_NamingTheSecond_WithoutPrintingIt(string id, string name, string message)
    {
        var services = Services(On(with: Slot(1, id, name, "high", "4", "20", "5", "0.2")));

        var reading = () => Chat(services);

        var refusal = reading.Should().Throw<OptionsValidationException>().Which;
        refusal.Failures.Should().ContainSingle().Which.Should().StartWith(message);
        refusal.Message.Should().NotContain(id).And.NotContain(name.Trim());
    }

    // SPEC section 23.3: a million tokens of each kind cost the model's own price, from the configuration.
    [Theory]
    [InlineData(1_000_000, 0, 0, 0, "4")]
    [InlineData(0, 1_000_000, 0, 0, "20")]
    [InlineData(0, 0, 1_000_000, 0, "5")]
    [InlineData(0, 0, 0, 1_000_000, "0.2")]
    public void CostOf_TakesEachKindOfTokens_AtItsOwnPrice(int input, int output, int cacheWrite, int cacheRead, string dollars)
    {
        var model = Chat(Services(On())).FirstModel();

        model.CostOf(input, output, cacheWrite, cacheRead).Should().Be(decimal.Parse(dollars, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void CostOf_IsWhatTheTokensReadAndWrittenCost_EachAtItsPrice()
    {
        var model = Chat(Services(On())).FirstModel();

        model.CostOf(46, 120, 3355, 3310).Should().Be(0.020021m);
    }

    // The same call costs each model at its own prices: Haiku 5.5's, under 100,000 tokens read (SPEC section 25.1).
    [Fact]
    public void CostOf_IsEachModelsOwn()
    {
        var chat = Chat(Services(On(with: Slot(1, "claude-haiku-5-5", "Haiku 5.5", "medium", "0.1", "0.5", "0.125", "0.01"))));

        chat.AvailableModels.Select(model => model.CostOf(46, 120, 3355, 3310)).Should().Equal(0.020021m, 0.000517075m);
    }

    [Fact]
    public void On_WithTheVectorizationOff_StopsTheStart_SayingWhy()
    {
        var services = Services(On(with: new() { ["Embeddings__Enabled"] = "false" }));

        var reading = () => Chat(services);

        reading.Should().Throw<OptionsValidationException>().WithMessage("*Embeddings:Enabled must be true when Chat:Enabled is true*");
    }

    [Fact]
    public void On_WithTheMonthlyLimitEmpty_AsComposePassesIt_StopsTheStart_NamingIt()
    {
        var services = Services(On(without: "Chat__MonthlyLimitUsd"), new() { ["Chat:MonthlyLimitUsd"] = "" });

        var reading = () => Chat(services);

        reading.Should().Throw<OptionsValidationException>().WithMessage("*Chat:MonthlyLimitUsd is needed*");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public void On_WithAMonthlyLimitThatIsntAboveZero_StopsTheStart_NamingIt(string value)
    {
        var services = Services(On(with: new() { ["Chat__MonthlyLimitUsd"] = value }));

        var reading = () => Chat(services);

        reading.Should().Throw<OptionsValidationException>()
            .WithMessage("*Chat:MonthlyLimitUsd is needed when Chat:Enabled is true, above 0*");
    }

    [Theory]
    [InlineData("Chat__MonthlyLimitUsd", "Chat:MonthlyLimitUsd is needed")]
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
