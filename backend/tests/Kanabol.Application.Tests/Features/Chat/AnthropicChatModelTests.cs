using System.IO.Pipelines;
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
/// one mark of the prompt cache included (section 23.7), the text or the tool calls it reads, the tokens apart by
/// price, the reply sent back as it came in the next round, and the failures turned into ChatFailedException without
/// the conversation or the key. The call to the real API is AnthropicChatModelProbe, by hand.
/// </summary>
public sealed class AnthropicChatModelTests
{
    private const string Key = "the-key-from-the-console";
    private const string Question = "Am uitat parola. Avem vreun task despre asta?";
    private const string Schema = """{"type":"object","properties":{"query":{"type":"string","description":"Ce se caută"}},"required":["query"]}""";

    private static readonly ChatTool _search = new("search_tasks", "Caută task-uri după înțeles.", Schema);

    private static AnthropicChatModel Model(FakeClaude claude, TimeSpan? timeout = null) => new(
        Options.Create(new ChatOptions { Enabled = true, MaxAnswerTokens = 2000, Timeout = timeout ?? TimeSpan.FromSeconds(30) }),
        Options.Create(new AnthropicChatOptions { Endpoint = "https://claude.invalid/", ApiKey = Key }),
        new HttpClient(claude));

    private static ChatRequest Asking(params ChatMessage[] messages) =>
        new(
            "claude-sonnet-5-5",
            "high",
            "Răspunzi doar din ce întorc uneltele.",
            [],
            messages.Length == 0 ? [new ChatMessage.FromPerson(Question)] : messages,
            [_search]);

    // SPEC section 25.3: the model and the effort are the request's, sent with every call, the effort in output_config.
    [Theory]
    [InlineData("claude-haiku-5-5", "low")]
    [InlineData("claude-opus-5-5", "xhigh")]
    [InlineData("claude-sonnet-5-5", "max")]
    public async Task Ask_SendsTheModelAndTheEffortOfTheRequest(string id, string effort)
    {
        var claude = new FakeClaude().Answers(FakeClaude.Text("Nu am găsit nimic.", model: id));

        var reply = await Model(claude).AskAsync(Asking() with { Model = id, Effort = effort }, CancellationToken.None);

        var request = claude.Requests.Should().ContainSingle().Subject;
        request.Body["model"]!.GetValue<string>().Should().Be(id);
        request.Body["output_config"]!["effort"]!.GetValue<string>().Should().Be(effort);
        reply.Model.Should().Be(id);
    }

    // One client serves every model of Chat:Models: each call goes to the model its request names.
    [Fact]
    public async Task Ask_TheSameClient_SendsEachCallToItsOwnModel()
    {
        var claude = new FakeClaude().Answers(FakeClaude.Text("Unu.")).Answers(FakeClaude.Text("Doi."));
        var model = Model(claude);

        await model.AskAsync(Asking() with { Model = "claude-haiku-5-5", Effort = "medium" }, CancellationToken.None);
        await model.AskAsync(Asking() with { Model = "claude-opus-5-5", Effort = "high" }, CancellationToken.None);

        claude.Requests.Select(request => (request.Body["model"]!.GetValue<string>(), request.Body["output_config"]!["effort"]!.GetValue<string>()))
            .Should().Equal(("claude-haiku-5-5", "medium"), ("claude-opus-5-5", "high"));
    }

    [Fact]
    public async Task Ask_SendsTheModelTheLimitTheInstructionsTheToolsAndTheQuestion_WithTheKey()
    {
        var claude = new FakeClaude().Answers(FakeClaude.Text("Nu am găsit nimic."));

        await Model(claude).AskAsync(Asking(), CancellationToken.None);

        var request = claude.Requests.Should().ContainSingle().Subject;
        request.Uri.AbsolutePath.Should().Be("/v1/messages");
        request.ApiKey.Should().Be(Key, "the SDK sends the key as Authorization: Bearer");
        request.Body["model"]!.GetValue<string>().Should().Be("claude-sonnet-5-5");
        request.Body["max_tokens"]!.GetValue<int>().Should().Be(2000);
        var instructions = request.Body["system"]!.AsArray().Should().ContainSingle().Subject!;
        instructions["type"]!.GetValue<string>().Should().Be("text");
        instructions["text"]!.GetValue<string>().Should().Be("Răspunzi doar din ce întorc uneltele.");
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

    // SPEC section 23.7: the API reads the tools first and the instructions next, the same in every round, so the one
    // mark at the end of the instructions keeps both; the messages change with each question, and carry none. With no
    // ttl, the cache keeps them for five minutes, the cheaper write.
    [Fact]
    public async Task Ask_MarksTheEndOfTheInstructions_ForThePromptCache_InEveryRound_AndNothingElse()
    {
        var claude = new FakeClaude()
            .Answers(FakeClaude.Tools(("toolu_1", """{"query":"Resetare parola"}""")))
            .Answers(FakeClaude.Text("Da, DEMO-11."));
        var model = Model(claude);
        var first = await model.AskAsync(Asking(), CancellationToken.None);

        await model.AskAsync(
            Asking(new ChatMessage.FromPerson(Question), new ChatMessage.FromModel(first), new ChatMessage.ToolResults([new("toolu_1", "[]")])),
            CancellationToken.None);

        claude.Requests.Should().HaveCount(2).And.OnlyContain(request =>
            JsonNode.DeepEquals(request.Body["system"]![0]!["cache_control"], JsonNode.Parse("""{"type":"ephemeral"}""")));
        claude.Requests.Select(request => CacheMarks(request.Body)).Should().Equal(1, 1);
    }

    // SPEC section 26.7: the history goes before the question, each earlier question as the person's turn and its
    // answer as the model's, a text alone, and the end of the last answer carries the second mark of the prompt cache.
    [Fact]
    public async Task Ask_SendsTheHistoryBeforeTheQuestion_AsTurnsOfThePersonAndTheModel_WithTheSecondMarkAtItsEnd()
    {
        var claude = new FakeClaude().Answers(FakeClaude.Text("Da, DEMO-30."));

        await Model(claude).AskAsync(
            Asking() with { History = [new("Avem un task despre parole?", "Da, DEMO-11."), new("Și despre emailuri?", "Nu am găsit nimic.")] },
            CancellationToken.None);

        var body = claude.Requests.Should().ContainSingle().Subject.Body;
        var messages = body["messages"]!.AsArray();
        messages.Select(message => message!["role"]!.GetValue<string>()).Should().Equal("user", "assistant", "user", "assistant", "user");
        messages[0]!["content"]!.GetValue<string>().Should().Be("Avem un task despre parole?");
        messages[1]!["content"]!.AsArray().Should().ContainSingle().Which!["text"]!.GetValue<string>().Should().Be("Da, DEMO-11.");
        messages[2]!["content"]!.GetValue<string>().Should().Be("Și despre emailuri?");
        var last = messages[3]!["content"]!.AsArray().Should().ContainSingle().Subject!;
        last["text"]!.GetValue<string>().Should().Be("Nu am găsit nimic.");
        JsonNode.DeepEquals(last["cache_control"], JsonNode.Parse("""{"type":"ephemeral"}""")).Should().BeTrue();
        messages[4]!["content"]!.GetValue<string>().Should().Be(Question);
        CacheMarks(body).Should().Be(2, "one at the end of the instructions, one at the end of the history");
    }

    // SPEC section 23.3: the API's input_tokens are only those read at the input price; it gives those written into
    // the prompt cache and those read from it apart, and ChatReply keeps them so.
    [Fact]
    public async Task Ask_ReadsTheTokensApartByPrice_ThePromptCachesToo()
    {
        var usage = new JsonObject
        {
            ["input_tokens"] = 46,
            ["output_tokens"] = 120,
            ["cache_creation_input_tokens"] = 3355,
            ["cache_read_input_tokens"] = 3310,
            ["cache_creation"] = new JsonObject { ["ephemeral_5m_input_tokens"] = 3355, ["ephemeral_1h_input_tokens"] = 0 },
            ["service_tier"] = "standard",
        };
        var claude = new FakeClaude().Answers(FakeClaude.Text("Da, DEMO-11.", usage: usage));

        var reply = await Model(claude).AskAsync(Asking(), CancellationToken.None);

        reply.Should().BeEquivalentTo(new { InputTokens = 46, OutputTokens = 120, CacheWriteTokens = 3355, CacheReadTokens = 3310 });
        reply.ReadTokens.Should().Be(46 + 3355 + 3310, "the model read the cached tokens too");
    }

    // Instructions too short for the cache are read at the input price: the usage then has the cache's tokens at 0,
    // or as null, or not at all.
    [Theory]
    [InlineData("0")]
    [InlineData("null")]
    [InlineData("")]
    public async Task Ask_WithNothingCached_ReadsTheCachesTokensAs0(string given)
    {
        var usage = new JsonObject { ["input_tokens"] = 1126, ["output_tokens"] = 333 };
        if (given.Length > 0)
        {
            usage["cache_creation_input_tokens"] = JsonNode.Parse(given);
            usage["cache_read_input_tokens"] = JsonNode.Parse(given);
        }

        var claude = new FakeClaude().Answers(FakeClaude.Text("Nu.", usage: usage));

        var reply = await Model(claude).AskAsync(Asking(), CancellationToken.None);

        reply.Should().BeEquivalentTo(new { InputTokens = 1126, OutputTokens = 333, CacheWriteTokens = 0, CacheReadTokens = 0 });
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
        var streaming = () => new TurnedOffChatModel().StreamAsync(Asking(), Listening([]), CancellationToken.None);

        await asking.Should().ThrowAsync<ChatFailedException>().WithMessage("*Chat:Enabled*");
        await streaming.Should().ThrowAsync<ChatFailedException>().WithMessage("*Chat:Enabled*");
    }

    // SPEC section 28: the same call, streamed, gives each piece of the text as it comes, then the same reply.
    [Fact]
    public async Task Stream_GivesEachPieceOfTheText_InOrder_ThenTheWholeReply_WithItsTokens()
    {
        var claude = new FakeClaude().Streams(FakeClaude.StreamedText(["Da, ", "DEMO-11 ", "e despre asta."], input: 1126, output: 333));
        List<string> pieces = [];

        var reply = await Model(claude).StreamAsync(Asking(), Listening(pieces), CancellationToken.None);

        pieces.Should().Equal("Da, ", "DEMO-11 ", "e despre asta.");
        reply.Should().BeEquivalentTo(new { End = ChatEnd.Answered, Text = "Da, DEMO-11 e despre asta.", InputTokens = 1126, OutputTokens = 333 });
        var request = claude.Requests.Should().ContainSingle().Subject;
        request.Body["stream"]!.GetValue<bool>().Should().BeTrue();
        request.Body["model"]!.GetValue<string>().Should().Be("claude-sonnet-5-5");
        CacheMarks(request.Body).Should().Be(1, "a streamed call is sent as a whole one is");
    }

    // The thinking and the tool calls aren't text: nothing reaches the listener, and the reply goes back as it came.
    [Fact]
    public async Task Stream_GivesNoPieceOfTheThinkingOrTheToolCalls_AndKeepsTheReplyToSendBack()
    {
        var claude = new FakeClaude()
            .Streams(FakeClaude.StreamedTools(("toolu_1", """{"query":"Resetare parola"}""")))
            .Answers(FakeClaude.Text("Da, DEMO-11."));
        List<string> pieces = [];
        var model = Model(claude);

        var reply = await model.StreamAsync(Asking(), Listening(pieces), CancellationToken.None);
        await model.AskAsync(
            Asking(new ChatMessage.FromPerson(Question), new ChatMessage.FromModel(reply), new ChatMessage.ToolResults([new("toolu_1", "[]")])),
            CancellationToken.None);

        pieces.Should().BeEmpty();
        reply.End.Should().Be(ChatEnd.AskedForTools);
        reply.ToolCalls.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Id = "toolu_1", Name = "search_tasks" });
        JsonNode.DeepEquals(JsonNode.Parse(reply.ToolCalls[0].Arguments), JsonNode.Parse("""{"query":"Resetare parola"}""")).Should().BeTrue();
        var given = claude.Requests[1].Body["messages"]![1]!["content"]!.AsArray();
        given.Select(block => block!["type"]!.GetValue<string>()).Should().Equal("thinking", "tool_use");
        given[0]!["signature"]!.GetValue<string>().Should().Be(FakeClaude.Signature);
    }

    // SPEC section 28: the stop closes the call. What came stays, with what was read from the first event and what
    // was written counted from the text, since the provider says it only at the end.
    [Fact]
    public async Task Stream_WhenStopped_ClosesTheCall_WithTheTextSoFar_AndTheTokensItKnows()
    {
        var claude = new FakeClaude().Streams(
            FakeClaude.StreamedText(["PORT-12 are o descriere ", "bună: cam 8 h"], input: 40, cacheRead: 3000, ends: false),
            holds: true);
        using var stop = new CancellationTokenSource();
        List<string> pieces = [];
        var listener = new ChatListener(
            piece =>
            {
                pieces.Add(piece);
                if (pieces.Count == 2)
                {
                    stop.Cancel();
                }

                return ValueTask.CompletedTask;
            },
            stop.Token);

        var reply = await Model(claude).StreamAsync(Asking(), listener, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        const string Written = "PORT-12 are o descriere bună: cam 8 h";
        reply.Should().BeEquivalentTo(new
        {
            End = ChatEnd.Stopped,
            Text = Written,
            InputTokens = 40,
            CacheReadTokens = 3000,
            OutputTokens = AnthropicChatModel.StoppedOutputTokens(Written, 1),
            ProviderContent = (string?)null,
        });
        reply.ToolCalls.Should().BeEmpty();
    }

    [Theory]
    [InlineData("", 7, 7)]
    [InlineData("abc", 0, 1)]
    [InlineData("abcd", 0, 2)]
    [InlineData("abcdef", 1, 2)]
    public void StoppedOutputTokens_CountsOnePerThreeCharacters_RoundedUp_NoFewerThanCounted(string text, int counted, int expected) =>
        AnthropicChatModel.StoppedOutputTokens(text, counted).Should().Be(expected);

    // A failure after some text is a failure: the text that came isn't an answer (SPEC section 28).
    [Fact]
    public async Task Stream_WhenTheApiFailsInTheMiddle_Fails_WithoutTheQuestion()
    {
        var claude = new FakeClaude().Streams(FakeClaude.StreamedText(["Da, "], ends: false) + FakeClaude.StreamedError());
        List<string> pieces = [];

        var streaming = () => Model(claude).StreamAsync(Asking(), Listening(pieces), CancellationToken.None);

        var failure = (await streaming.Should().ThrowAsync<ChatFailedException>()).Which;
        failure.Message.Should().Contain("in the middle of its reply").And.NotContain(Question).And.NotContain(Key);
        pieces.Should().Equal("Da, ");
        claude.Requests.Should().ContainSingle("text already went to the person, so the call isn't tried again");
    }

    [Fact]
    public async Task Stream_WhenTheApiIsOverloadedBeforeTheFirstPiece_TriesOnceMore()
    {
        var claude = new FakeClaude().Refuses((HttpStatusCode)529).Streams(FakeClaude.StreamedText(["Da."]));
        List<string> pieces = [];

        var reply = await Model(claude).StreamAsync(Asking(), Listening(pieces), CancellationToken.None);

        reply.Text.Should().Be("Da.");
        pieces.Should().Equal("Da.");
        claude.Requests.Should().HaveCount(1 + AnthropicChatModel.Retries);
    }

    // A stream that stops sending is a call that didn't answer: Chat:Timeout holds the whole call, as a whole one's.
    [Fact]
    public async Task Stream_WhenThePiecesStopComing_FailsAfterTheTimeout()
    {
        var claude = new FakeClaude().Streams(FakeClaude.StreamedText(["Da, "], ends: false), holds: true);
        List<string> pieces = [];

        var streaming = () => Model(claude, timeout: TimeSpan.FromMilliseconds(500))
            .StreamAsync(Asking(), Listening(pieces), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(20));

        await streaming.Should().ThrowAsync<ChatFailedException>().WithMessage("*didn't answer in 00:00:00.5*");
        pieces.Should().Equal("Da, ");
    }

    private static ChatListener Listening(List<string> pieces) =>
        new(piece =>
        {
            pieces.Add(piece);
            return ValueTask.CompletedTask;
        }, CancellationToken.None);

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
                ["Chat:Models:0:Id"] = "claude-opus-5-5",
                ["Chat:Models:0:Name"] = "Opus 5.5",
                ["Chat:Models:0:Effort"] = "medium",
                ["Chat:Models:0:InputUsdPerMillionTokens"] = "4",
                ["Chat:Models:0:OutputUsdPerMillionTokens"] = "20",
                ["Chat:Models:0:CacheWriteUsdPerMillionTokens"] = "5",
                ["Chat:Models:0:CacheReadUsdPerMillionTokens"] = "0.2",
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
    }

    /// <summary>Answers as the Messages API does, with the answers a test lined up, and keeps what it was sent.</summary>
    private sealed class FakeClaude : HttpMessageHandler
    {
        public const string Signature = "signature-of-the-thinking";

        private readonly Queue<Answer> _answers = new();

        public List<SeenRequest> Requests { get; } = [];

        public bool Unreachable { get; init; }

        public TimeSpan Delay { get; init; }

        /// <summary>A text reply, with the usage given whole, as the API writes it, or with only these two tokens.</summary>
        public static string Text(
            string text, string stopReason = "end_turn", string model = "claude-opus-5-5", int input = 10, int output = 5, JsonObject? usage = null) =>
            Message(new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text, ["citations"] = null }), stopReason, model, usage ?? Usage(input, output));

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

            return Message(content, "tool_use", "claude-opus-5-5", Usage(575, 121));
        }

        /// <summary>
        /// A text reply as the API streams it: the start, with what was read, a delta for each piece, then the end,
        /// with what was written, unless it doesn't end, as a stream cut off or stopped.
        /// </summary>
        public static string StreamedText(IEnumerable<string> pieces, int input = 10, int output = 5, int cacheRead = 0, bool ends = true)
        {
            var events = new StringBuilder(Started(input, cacheRead));
            events.Append(Event("content_block_start", new JsonObject
            {
                ["type"] = "content_block_start",
                ["index"] = 0,
                ["content_block"] = new JsonObject { ["type"] = "text", ["text"] = "" },
            }));
            foreach (var piece in pieces)
            {
                events.Append(Delta(0, new JsonObject { ["type"] = "text_delta", ["text"] = piece }));
            }

            if (ends)
            {
                events.Append(Event("content_block_stop", new JsonObject { ["type"] = "content_block_stop", ["index"] = 0 })).Append(Ended("end_turn", output));
            }

            return events.ToString();
        }

        /// <summary>A reply that thinks, then asks for the search, as the API streams it.</summary>
        public static string StreamedTools(params (string Id, string Input)[] calls)
        {
            var events = new StringBuilder(Started(575, 0));
            events.Append(Block(0, new JsonObject { ["type"] = "thinking", ["thinking"] = "", ["signature"] = "" }))
                .Append(Delta(0, new JsonObject { ["type"] = "signature_delta", ["signature"] = Signature }))
                .Append(Event("content_block_stop", new JsonObject { ["type"] = "content_block_stop", ["index"] = 0 }));
            for (var at = 0; at < calls.Length; at++)
            {
                events.Append(Block(at + 1, new JsonObject { ["type"] = "tool_use", ["id"] = calls[at].Id, ["name"] = "search_tasks", ["input"] = new JsonObject() }))
                    .Append(Delta(at + 1, new JsonObject { ["type"] = "input_json_delta", ["partial_json"] = calls[at].Input }))
                    .Append(Event("content_block_stop", new JsonObject { ["type"] = "content_block_stop", ["index"] = at + 1 }));
            }

            return events.Append(Ended("tool_use", 121)).ToString();
        }

        /// <summary>The error the API may send in the middle of a stream; it may quote what it was sent.</summary>
        public static string StreamedError() =>
            Event("error", new JsonObject
            {
                ["type"] = "error",
                ["error"] = new JsonObject { ["type"] = "overloaded_error", ["message"] = $"Overloaded: {Question}" },
            });

        public FakeClaude Answers(string body)
        {
            _answers.Enqueue(new Answer(HttpStatusCode.OK, body));
            return this;
        }

        /// <summary>The next call is answered with these events, as they come; holding, the stream stays open after them.</summary>
        public FakeClaude Streams(string events, bool holds = false)
        {
            _answers.Enqueue(new Answer(HttpStatusCode.OK, events, Streamed: true, Holds: holds));
            return this;
        }

        public FakeClaude Refuses(HttpStatusCode status)
        {
            // The API says why, and it may quote what it was sent: none of that may reach the failure's message.
            var error = new JsonObject { ["type"] = "some_error", ["message"] = $"Wrong request: {Question}" };
            _answers.Enqueue(new Answer(status, new JsonObject { ["type"] = "error", ["error"] = error }.ToJsonString()));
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
            var answer = _answers.Dequeue();
            if (!answer.Streamed)
            {
                return new HttpResponseMessage(answer.Status) { Content = new StringContent(answer.Body, Encoding.UTF8, "application/json") };
            }

            // Through a pipe, so the events reach the reader as they're written and a holding stream stays open.
            var pipe = new Pipe();
            await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(answer.Body), cancellationToken);
            if (!answer.Holds)
            {
                await pipe.Writer.CompleteAsync();
            }

            var content = new StreamContent(pipe.Reader.AsStream());
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
            return new HttpResponseMessage(answer.Status) { Content = content };
        }

        private static JsonObject Usage(int input, int output) => new() { ["input_tokens"] = input, ["output_tokens"] = output };

        private static string Event(string name, JsonObject data) => $"event: {name}\ndata: {data.ToJsonString()}\n\n";

        private static string Started(int input, int cacheRead) =>
            Event("message_start", new JsonObject
            {
                ["type"] = "message_start",
                ["message"] = new JsonObject
                {
                    ["id"] = "msg_test",
                    ["type"] = "message",
                    ["role"] = "assistant",
                    ["model"] = "claude-opus-5-5",
                    ["content"] = new JsonArray(),
                    ["stop_reason"] = null,
                    ["stop_sequence"] = null,
                    ["usage"] = new JsonObject { ["input_tokens"] = input, ["output_tokens"] = 1, ["cache_creation_input_tokens"] = 0, ["cache_read_input_tokens"] = cacheRead },
                },
            });

        private static string Block(int index, JsonObject block) =>
            Event("content_block_start", new JsonObject { ["type"] = "content_block_start", ["index"] = index, ["content_block"] = block });

        private static string Delta(int index, JsonObject delta) =>
            Event("content_block_delta", new JsonObject { ["type"] = "content_block_delta", ["index"] = index, ["delta"] = delta });

        private static string Ended(string stopReason, int output) =>
            Event("message_delta", new JsonObject
            {
                ["type"] = "message_delta",
                ["delta"] = new JsonObject { ["stop_reason"] = stopReason, ["stop_sequence"] = null },
                ["usage"] = new JsonObject { ["output_tokens"] = output },
            })
            + Event("message_stop", new JsonObject { ["type"] = "message_stop" });

        private static string Message(JsonArray content, string stopReason, string model, JsonObject usage) =>
            new JsonObject
            {
                ["id"] = "msg_test",
                ["type"] = "message",
                ["role"] = "assistant",
                ["model"] = model,
                ["content"] = content,
                ["stop_reason"] = stopReason,
                ["stop_sequence"] = null,
                ["usage"] = usage,
            }.ToJsonString();
    }

    /// <summary>How many marks of the prompt cache a request carries, wherever they are in it.</summary>
    private static int CacheMarks(JsonNode? node) => node switch
    {
        JsonObject members => members.Sum(member => (member.Key == "cache_control" ? 1 : 0) + CacheMarks(member.Value)),
        JsonArray items => items.Sum(CacheMarks),
        _ => 0,
    };

    private sealed record SeenRequest(Uri Uri, string ApiKey, JsonNode Body);

    private sealed record Answer(HttpStatusCode Status, string Body, bool Streamed = false, bool Holds = false);
}
