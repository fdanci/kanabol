using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat;
using Kanabol.Infrastructure;
using Kanabol.Infrastructure.Chat;
using Kanabol.Infrastructure.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// The Claude API model against fake answers, with no network and no key (SPEC section 20.6): what it sends, the
/// text or the tool calls it reads, the tokens, the reply sent back as it came in the next round, and the failures
/// turned into ChatFailedException without the conversation or the key. The call to the real API is
/// AnthropicChatModelProbe, by hand.
/// </summary>
public sealed class AnthropicChatModelTests
{
    private const string Key = "the-key-from-the-console";
    private const string Question = "Am uitat parola. Avem vreun task despre asta?";
    private const string Schema = """{"type":"object","properties":{"query":{"type":"string","description":"Ce se caută"}},"required":["query"]}""";

    private static readonly ChatTool _search = new("search_tasks", "Caută task-uri după înțeles.", Schema);

    private static AnthropicChatModel Model(FakeClaude claude, TimeSpan? timeout = null) => new(
        Options.Create(new ChatOptions { Enabled = true, Model = "claude-opus-5-5", MaxAnswerTokens = 2000, Timeout = timeout ?? TimeSpan.FromSeconds(30) }),
        Options.Create(new AnthropicChatOptions { Endpoint = "https://claude.invalid/", ApiKey = Key }),
        new HttpClient(claude));

    private static ChatRequest Asking(params ChatMessage[] messages) =>
        new("Răspunzi doar din ce întorc uneltele.", messages.Length == 0 ? [new ChatMessage.FromPerson(Question)] : messages, [_search]);

    [Fact]
    public async Task Ask_SendsTheModelTheLimitTheInstructionsTheToolsAndTheQuestion_WithTheKey()
    {
        var claude = new FakeClaude().Answers(FakeClaude.Text("Nu am găsit nimic."));

        await Model(claude).AskAsync(Asking(), CancellationToken.None);

        var request = claude.Requests.Should().ContainSingle().Subject;
        request.Uri.AbsolutePath.Should().Be("/v1/messages");
        request.ApiKey.Should().Be(Key, "the SDK sends the key as Authorization: Bearer");
        request.Body["model"]!.GetValue<string>().Should().Be("claude-opus-5-5");
        request.Body["max_tokens"]!.GetValue<int>().Should().Be(2000);
        request.Body["system"]!.GetValue<string>().Should().Be("Răspunzi doar din ce întorc uneltele.");
        var tool = request.Body["tools"]!.AsArray().Should().ContainSingle().Subject!;
        tool["name"]!.GetValue<string>().Should().Be("search_tasks");
        tool["description"]!.GetValue<string>().Should().Be("Caută task-uri după înțeles.");
        JsonNode.DeepEquals(tool["input_schema"], JsonNode.Parse(Schema)).Should().BeTrue("the schema goes as the application wrote it");
        var message = request.Body["messages"]!.AsArray().Should().ContainSingle().Subject!;
        message["role"]!.GetValue<string>().Should().Be("user");
        message["content"]!.GetValue<string>().Should().Be(Question);
    }

    [Fact]
    public async Task Ask_ReadsATextAnswer_WithItsTokensAndTheModelThatAnswered()
    {
        var claude = new FakeClaude().Answers(FakeClaude.Text("Da, DEMO-11.", model: "claude-opus-5-5-20261001", input: 1126, output: 333));

        var reply = await Model(claude).AskAsync(Asking(), CancellationToken.None);

        reply.Should().BeEquivalentTo(new
        {
            End = ChatEnd.Answered,
            Text = "Da, DEMO-11.",
            Model = "claude-opus-5-5-20261001",
            InputTokens = 1126,
            OutputTokens = 333,
        });
        reply.ToolCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task Ask_ReadsEveryToolCallOfOneReply_WithTheArgumentsAsJson()
    {
        var claude = new FakeClaude().Answers(FakeClaude.Tools(("toolu_1", """{"query":"Resetare parola uitata"}"""), ("toolu_2", """{"query":"Cont blocat"}""")));

        var reply = await Model(claude).AskAsync(Asking(), CancellationToken.None);

        reply.End.Should().Be(ChatEnd.AskedForTools);
        reply.Text.Should().BeEmpty();
        reply.ToolCalls.Should().HaveCount(2);
        reply.ToolCalls[0].Should().BeEquivalentTo(new { Id = "toolu_1", Name = "search_tasks" });
        JsonNode.DeepEquals(JsonNode.Parse(reply.ToolCalls[0].Arguments), JsonNode.Parse("""{"query":"Resetare parola uitata"}""")).Should().BeTrue();
        reply.ToolCalls[1].Id.Should().Be("toolu_2");
    }

    [Fact]
    public async Task Ask_InTheNextRound_SendsTheReplyBackAsItCame_ThenOneMessageWithEveryResult()
    {
        var claude = new FakeClaude()
            .Answers(FakeClaude.Tools(("toolu_1", """{"query":"Resetare parola"}"""), ("toolu_2", """{"query":"Cont blocat"}""")))
            .Answers(FakeClaude.Text("Da, DEMO-11."));
        var model = Model(claude);
        var first = await model.AskAsync(Asking(), CancellationToken.None);

        await model.AskAsync(
            Asking(
                new ChatMessage.FromPerson(Question),
                new ChatMessage.FromModel(first),
                new ChatMessage.ToolResults([new("toolu_1", """[{"key":"DEMO-11"}]"""), new("toolu_2", "Proiectul nu există.", Failed: true)])),
            CancellationToken.None);

        var messages = claude.Requests[1].Body["messages"]!.AsArray();
        messages.Select(message => message!["role"]!.GetValue<string>()).Should().Equal("user", "assistant", "user");
        var given = messages[1]!["content"]!.AsArray();
        given.Select(block => block!["type"]!.GetValue<string>()).Should().Equal("thinking", "tool_use", "tool_use");
        given[0]!["signature"]!.GetValue<string>().Should().Be(FakeClaude.Signature, "the API refuses a thinking block without the signature it gave");
        given[1]!["id"]!.GetValue<string>().Should().Be("toolu_1");
        JsonNode.DeepEquals(given[1]!["input"], JsonNode.Parse("""{"query":"Resetare parola"}""")).Should().BeTrue();
        var results = messages[2]!["content"]!.AsArray();
        results.Select(block => block!["type"]!.GetValue<string>()).Should().Equal("tool_result", "tool_result");
        results[0]!["tool_use_id"]!.GetValue<string>().Should().Be("toolu_1");
        results[0]!["content"]!.GetValue<string>().Should().Be("""[{"key":"DEMO-11"}]""");
        results[1]!["tool_use_id"]!.GetValue<string>().Should().Be("toolu_2");
        results[1]!["is_error"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task Ask_WithAReplyThatDidntComeFromThisModel_RebuildsItFromItsTextAndToolCalls()
    {
        var claude = new FakeClaude().Answers(FakeClaude.Text("Da."));
        var elsewhere = new ChatReply(ChatEnd.AskedForTools, "Caut.", [new("toolu_9", "search_tasks", """{"query":"Parole"}""")], "another", 1, 1);

        await Model(claude).AskAsync(
            Asking(new ChatMessage.FromPerson(Question), new ChatMessage.FromModel(elsewhere), new ChatMessage.ToolResults([new("toolu_9", "[]")])),
            CancellationToken.None);

        var given = claude.Requests[0].Body["messages"]![1]!["content"]!.AsArray();
        given.Select(block => block!["type"]!.GetValue<string>()).Should().Equal("text", "tool_use");
        given[0]!["text"]!.GetValue<string>().Should().Be("Caut.");
        given[1]!["id"]!.GetValue<string>().Should().Be("toolu_9");
    }

    [Theory]
    [InlineData("max_tokens", ChatEnd.CutShort)]
    [InlineData("refusal", ChatEnd.Refused)]
    [InlineData("end_turn", ChatEnd.Answered)]
    public async Task Ask_SaysHowTheReplyEnded(string stopReason, ChatEnd expected)
    {
        var claude = new FakeClaude().Answers(FakeClaude.Text("Un text", stopReason: stopReason));

        var reply = await Model(claude).AskAsync(Asking(), CancellationToken.None);

        reply.End.Should().Be(expected);
    }

    [Fact]
    public async Task Ask_WithAnEndItDoesntKnow_Fails_NamingIt()
    {
        var claude = new FakeClaude().Answers(FakeClaude.Text("Un text", stopReason: "pause_turn"));

        var asking = () => Model(claude).AskAsync(Asking(), CancellationToken.None);

        await asking.Should().ThrowAsync<ChatFailedException>().WithMessage("*pause_turn*");
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Ask_WhenTheApiRefuses_Fails_WithTheStatus_AndNeitherTheKeyNorTheQuestion(HttpStatusCode status)
    {
        var claude = new FakeClaude().Refuses(status);

        var asking = () => Model(claude).AskAsync(Asking(), CancellationToken.None);

        var failure = (await asking.Should().ThrowAsync<ChatFailedException>()).Which;
        failure.Message.Should().Contain(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture));
        failure.Message.Should().NotContain(Key).And.NotContain(Question).And.NotContain("parola");
        claude.Requests.Should().ContainSingle("a refusal that can't pass isn't tried again");
    }

    [Fact]
    public async Task Ask_WhenTheApiIsOverloaded_TriesOnceMore_ThenAnswers()
    {
        var claude = new FakeClaude().Refuses((HttpStatusCode)529).Answers(FakeClaude.Text("Da, DEMO-11."));

        var reply = await Model(claude).AskAsync(Asking(), CancellationToken.None);

        reply.Text.Should().Be("Da, DEMO-11.");
        claude.Requests.Should().HaveCount(1 + AnthropicChatModel.Retries);
    }

    [Fact]
    public async Task Ask_WhenTheApiCantBeReached_Fails_SayingSo()
    {
        var claude = new FakeClaude { Unreachable = true };

        var asking = () => Model(claude).AskAsync(Asking(), CancellationToken.None);

        var failure = (await asking.Should().ThrowAsync<ChatFailedException>()).Which;
        failure.Message.Should().Contain("couldn't be reached").And.NotContain(Key);
    }

    [Fact]
    public async Task Ask_WhenTheApiTakesLongerThanTheTimeout_Fails_SayingHowLongItWaited()
    {
        var claude = new FakeClaude { Delay = TimeSpan.FromSeconds(20) }.Answers(FakeClaude.Text("Prea târziu."));

        var asking = () => Model(claude, timeout: TimeSpan.FromMilliseconds(200)).AskAsync(Asking(), CancellationToken.None);

        await asking.Should().ThrowAsync<ChatFailedException>().WithMessage("*didn't answer in 00:00:00.2*");
    }

    [Fact]
    public async Task Ask_WhenTheCallerGivesUp_Stops_AsACancellationNotAFailure()
    {
        var claude = new FakeClaude { Delay = TimeSpan.FromSeconds(20) }.Answers(FakeClaude.Text("Prea târziu."));
        using var givingUp = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var asking = () => Model(claude).AskAsync(Asking(), givingUp.Token);

        await asking.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task TurnedOff_RefusesEveryCall()
    {
        var asking = () => new TurnedOffChatModel().AskAsync(Asking(), CancellationToken.None);

        await asking.Should().ThrowAsync<ChatFailedException>().WithMessage("*Chat:Enabled*");
    }

    [Theory]
    [InlineData(false, typeof(TurnedOffChatModel))]
    [InlineData(true, typeof(AnthropicChatModel))]
    public void TheApp_GetsTheClaudeApiOnlyWhenTheChatIsOn(bool enabled, Type expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Host=localhost;Database=unused",
                ["Jwt:Secret"] = "only-for-these-tests-and-long-enough-to-pass",
                ["Storage:Root"] = Path.GetTempPath(),
                ["Storage:AllowedExtensions"] = "pdf",
                ["Embeddings:Enabled"] = "true",
                ["Embeddings:Model"] = "text-embedding-3-small",
                ["Embeddings:UsdPerMillionTokens"] = "0.025",
                ["Embeddings:Azure:Endpoint"] = "https://example.cognitiveservices.azure.com/",
                ["Embeddings:Azure:Deployment"] = "my-deployment",
                ["Embeddings:Azure:ApiKey"] = "the-other-key",
                ["Chat:Enabled"] = enabled.ToString(),
                ["Chat:Model"] = "claude-opus-5-5",
                ["Chat:InputUsdPerMillionTokens"] = "4",
                ["Chat:OutputUsdPerMillionTokens"] = "20",
                ["Chat:MonthlyLimitUsd"] = "50",
                ["Chat:Anthropic:ApiKey"] = Key,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        var model = provider.GetRequiredService<IChatModel>();

        model.Should().BeOfType(expected);
        model.Name.Should().Be(enabled ? "claude-opus-5-5" : "");
    }

    /// <summary>Answers as the Messages API does, with the answers a test lined up, and keeps what it was sent.</summary>
    private sealed class FakeClaude : HttpMessageHandler
    {
        public const string Signature = "signature-of-the-thinking";

        private readonly Queue<(HttpStatusCode Status, string Body)> _answers = new();

        public List<SeenRequest> Requests { get; } = [];

        public bool Unreachable { get; init; }

        public TimeSpan Delay { get; init; }

        public static string Text(string text, string stopReason = "end_turn", string model = "claude-opus-5-5", int input = 10, int output = 5) =>
            Message(new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text, ["citations"] = null }), stopReason, model, input, output);

        /// <summary>A reply that thought first, then asked for the search once per pair, as the real model did by hand.</summary>
        public static string Tools(params (string Id, string Input)[] calls)
        {
            var content = new JsonArray(new JsonObject { ["type"] = "thinking", ["thinking"] = "", ["signature"] = Signature });
            foreach (var (id, input) in calls)
            {
                content.Add(new JsonObject
                {
                    ["type"] = "tool_use",
                    ["id"] = id,
                    ["name"] = "search_tasks",
                    ["input"] = JsonNode.Parse(input),
                    ["caller"] = new JsonObject { ["type"] = "direct" },
                });
            }

            return Message(content, "tool_use", "claude-opus-5-5", 575, 121);
        }

        public FakeClaude Answers(string body)
        {
            _answers.Enqueue((HttpStatusCode.OK, body));
            return this;
        }

        public FakeClaude Refuses(HttpStatusCode status)
        {
            // The API says why, and it may quote what it was sent: none of that may reach the failure's message.
            var error = new JsonObject { ["type"] = "some_error", ["message"] = $"Wrong request: {Question}" };
            _answers.Enqueue((status, new JsonObject { ["type"] = "error", ["error"] = error }.ToJsonString()));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            Requests.Add(new SeenRequest(request.RequestUri!, request.Headers.Authorization?.Parameter ?? "", body));
            if (Unreachable)
            {
                throw new HttpRequestException("No such host is known.");
            }

            await Task.Delay(Delay, cancellationToken);
            var (status, answer) = _answers.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }

        private static string Message(JsonArray content, string stopReason, string model, int input, int output) =>
            new JsonObject
            {
                ["id"] = "msg_test",
                ["type"] = "message",
                ["role"] = "assistant",
                ["model"] = model,
                ["content"] = content,
                ["stop_reason"] = stopReason,
                ["stop_sequence"] = null,
                ["usage"] = new JsonObject { ["input_tokens"] = input, ["output_tokens"] = output },
            }.ToJsonString();
    }

    private sealed record SeenRequest(Uri Uri, string ApiKey, JsonNode Body);
}
