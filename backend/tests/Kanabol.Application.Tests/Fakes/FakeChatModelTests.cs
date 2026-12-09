using Kanabol.Application.Abstractions;
using Kanabol.Tests.Shared.Fakes;

namespace Kanabol.Application.Tests.Fakes;

/// <summary>
/// The fake chat model the other tests lean on (SPEC sections 20.6 and 25.9): it gives the replies a test lined up,
/// in order, each naming the model asked; it keeps each request, with its model and effort; its tokens grow with the
/// conversation; told to, it keeps the instructions and the tools in a prompt cache of each model, as the provider
/// does (sections 23.7 and 25.3); it fails on demand, then recovers; and it refuses what the provider refuses: a reply
/// given back changed or to another model, a tool call without its result, a result nobody asked for.
/// </summary>
public sealed class FakeChatModelTests
{
    private const string Search = """{"query":"Resetare parola"}""";

    private static readonly ChatTool _searchTool = new("search_tasks", "Caută task-uri după înțeles.", """{"type":"object"}""");

    private static ChatRequest Asking(params ChatMessage[] messages) => AskingModel(FakeChatModel.DefaultId, messages);

    private static ChatRequest AskingModel(string model, params ChatMessage[] messages) =>
        new(model, FakeChatModel.DefaultEffort, "Răspunzi doar din ce întorc uneltele.", [], messages, [_searchTool]);

    private static ChatMessage.FromPerson Question(string text = "Avem un task despre parole?") => new(text);

    [Fact]
    public async Task Ask_GivesTheRepliesInTheOrderTheTestLinedThemUp()
    {
        var model = new FakeChatModel().AskFor(("search_tasks", Search)).Answer("Da, DEMO-11.");

        var first = await model.AskAsync(Asking(Question()), CancellationToken.None);
        var second = await model.AskAsync(
            Asking(Question(), new ChatMessage.FromModel(first), new ChatMessage.ToolResults([new(first.ToolCalls[0].Id, "[]")])),
            CancellationToken.None);

        first.Should().BeEquivalentTo(new { End = ChatEnd.AskedForTools, Text = "", Model = FakeChatModel.DefaultId });
        first.ToolCalls.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Name = "search_tasks", Arguments = Search });
        second.Should().BeEquivalentTo(new { End = ChatEnd.Answered, Text = "Da, DEMO-11." });
        second.ToolCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task Ask_ForSeveralToolsAtOnce_GivesEachCallItsOwnId()
    {
        var model = new FakeChatModel().AskFor(("search_tasks", Search), ("search_tasks", """{"query":"Cont blocat"}"""));

        var reply = await model.AskAsync(Asking(Question()), CancellationToken.None);

        reply.ToolCalls.Should().HaveCount(2);
        reply.ToolCalls.Select(call => call.Id).Should().OnlyHaveUniqueItems();
    }

    // The provider names the model that answered, which so far has been the very id asked for (SPEC section 25.6).
    [Fact]
    public async Task Ask_AnswersAsTheModelAsked_AndKeepsTheModelAndTheEffortOfEachRequest()
    {
        var model = new FakeChatModel().Answer("De la Haiku.").Answer("De la Sonnet.");

        var haiku = await model.AskAsync(AskingModel("claude-haiku-5-5", Question()) with { Effort = "low" }, CancellationToken.None);
        var sonnet = await model.AskAsync(AskingModel("claude-sonnet-5-5", Question()) with { Effort = "high" }, CancellationToken.None);

        haiku.Model.Should().Be("claude-haiku-5-5");
        sonnet.Model.Should().Be("claude-sonnet-5-5");
        model.Calls.Select(call => (call.Model, call.Effort)).Should().Equal(("claude-haiku-5-5", "low"), ("claude-sonnet-5-5", "high"));
    }

    [Fact]
    public async Task Ask_CountsTheWholeConversationAsInput_SoTheSecondRoundCostsMore()
    {
        var model = new FakeChatModel().AskFor(("search_tasks", Search)).Answer("Da, DEMO-11.");
        var question = Asking(Question());

        var first = await model.AskAsync(question, CancellationToken.None);
        var followUp = Asking(Question(), new ChatMessage.FromModel(first), new ChatMessage.ToolResults([new(first.ToolCalls[0].Id, new string('x', 400))]));
        var second = await model.AskAsync(followUp, CancellationToken.None);

        first.InputTokens.Should().Be(FakeChatModel.InputTokensOf(question));
        first.OutputTokens.Should().Be(FakeChatModel.TokensOf("search_tasks") + FakeChatModel.TokensOf(Search));
        second.InputTokens.Should().Be(first.InputTokens + first.OutputTokens + 100);
        second.OutputTokens.Should().Be(FakeChatModel.TokensOf("Da, DEMO-11."));
    }

    [Fact]
    public async Task WithoutCaching_ReadsEveryTokenAtTheInputPrice()
    {
        var model = new FakeChatModel().Answer("Unu.").Answer("Doi.");
        var question = Asking(Question());

        var replies = new[] { await model.AskAsync(question, CancellationToken.None), await model.AskAsync(question, CancellationToken.None) };

        replies.Should().OnlyContain(reply =>
            reply.InputTokens == FakeChatModel.InputTokensOf(question) && reply.CacheWriteTokens == 0 && reply.CacheReadTokens == 0);
    }

    // As the provider does with the mark AnthropicChatModel puts at the end of the instructions.
    [Fact]
    public async Task Caching_TheFirstRequestWritesTheInstructionsAndTheToolsIntoTheCache_TheNextOnesReadThemFromIt()
    {
        var model = new FakeChatModel().Caching().AskFor(("search_tasks", Search)).Answer("Da, DEMO-11.").Answer("Tot DEMO-11.");
        var question = Asking(Question());
        var prefix = FakeChatModel.PrefixTokensOf(question);

        var first = await model.AskAsync(question, CancellationToken.None);
        var followUp = Asking(Question(), new ChatMessage.FromModel(first), new ChatMessage.ToolResults([new(first.ToolCalls[0].Id, "[]")]));
        var second = await model.AskAsync(followUp, CancellationToken.None);
        var nextQuestion = await model.AskAsync(Asking(Question("Și despre conturi?")), CancellationToken.None);

        prefix.Should().BePositive();
        first.Should().BeEquivalentTo(new { InputTokens = FakeChatModel.InputTokensOf(question) - prefix, CacheWriteTokens = prefix, CacheReadTokens = 0 });
        second.Should().BeEquivalentTo(new { InputTokens = FakeChatModel.InputTokensOf(followUp) - prefix, CacheWriteTokens = 0, CacheReadTokens = prefix });
        nextQuestion.Should().BeEquivalentTo(new { CacheWriteTokens = 0, CacheReadTokens = prefix });
        second.ReadTokens.Should().Be(FakeChatModel.InputTokensOf(followUp), "the cache changes the price of what the model reads, not how much");
    }

    // The next day's instructions have another date: the cache holds them byte for byte, so they're a new entry.
    [Fact]
    public async Task Caching_OtherInstructions_AreWrittenIntoTheCacheAgain()
    {
        var model = new FakeChatModel().Caching().Answer("Unu.").Answer("Doi.");
        await model.AskAsync(Asking(Question()), CancellationToken.None);
        var tomorrow = Asking(Question()) with { Instructions = "Răspunzi doar din ce întorc uneltele. Azi e 2026-12-03." };

        var reply = await model.AskAsync(tomorrow, CancellationToken.None);

        reply.Should().BeEquivalentTo(new { CacheWriteTokens = FakeChatModel.PrefixTokensOf(tomorrow), CacheReadTokens = 0 });
    }

    // Each model has its own cache, so the first question on another model writes the same text again (SPEC section 25.3).
    [Fact]
    public async Task Caching_AnotherModel_WritesTheSameInstructionsIntoItsOwnCache()
    {
        var model = new FakeChatModel().Caching().Answer("Unu.").Answer("Doi.").Answer("Trei.");
        await model.AskAsync(Asking(Question()), CancellationToken.None);

        var other = await model.AskAsync(AskingModel("claude-haiku-5-5", Question()), CancellationToken.None);
        var again = await model.AskAsync(AskingModel("claude-haiku-5-5", Question()), CancellationToken.None);

        var prefix = FakeChatModel.PrefixTokensOf(Asking(Question()));
        other.Should().BeEquivalentTo(new { CacheWriteTokens = prefix, CacheReadTokens = 0 });
        again.Should().BeEquivalentTo(new { CacheWriteTokens = 0, CacheReadTokens = prefix });
    }

    // SPEC section 26.7: the history is read like the rest of what the model reads, so it costs at the input price.
    [Fact]
    public async Task Ask_CountsTheHistoryAsInput()
    {
        var model = new FakeChatModel().Answer("Unu.").Answer("Doi.");
        var alone = Asking(Question());
        var withHistory = Asking(Question()) with { History = [new ChatTurn("Avem un task despre conturi?", "Da, DEMO-30.")] };

        var first = await model.AskAsync(alone, CancellationToken.None);
        var second = await model.AskAsync(withHistory, CancellationToken.None);

        FakeChatModel.HistoryTokensOf(withHistory).Should().Be(FakeChatModel.TokensOf("Avem un task despre conturi?") + FakeChatModel.TokensOf("Da, DEMO-30."));
        second.InputTokens.Should().Be(first.InputTokens + FakeChatModel.HistoryTokensOf(withHistory));
    }

    // As the provider does with the second mark AnthropicChatModel puts at the end of the history: the question's next
    // rounds read the whole history, and the conversation's next question reads the turns it starts with and writes
    // its new one; a request without history makes no entry of its own.
    [Fact]
    public async Task Caching_TheHistoryIsWrittenAfterTheInstructions_ThenReadUpToWhereTheNextRequestDiffers()
    {
        var model = new FakeChatModel().Caching().Answer("Unu.").Answer("Doi.").Answer("Trei.").Answer("Patru.");
        await model.AskAsync(Asking(Question()), CancellationToken.None);
        ChatTurn[] turns = [new("Avem un task despre parole?", "Da, DEMO-11."), new("Și despre conturi?", "Da, DEMO-30.")];
        var second = Asking(Question("Și despre conturi?")) with { History = turns[..1] };
        var third = Asking(Question("Care e mai vechi?")) with { History = turns };
        var prefix = FakeChatModel.PrefixTokensOf(second);
        var firstTurn = FakeChatModel.HistoryTokensOf(second);

        var written = await model.AskAsync(second, CancellationToken.None);
        var read = await model.AskAsync(second, CancellationToken.None);
        var grown = await model.AskAsync(third, CancellationToken.None);

        written.Should().BeEquivalentTo(new { CacheReadTokens = prefix, CacheWriteTokens = firstTurn });
        read.Should().BeEquivalentTo(new { CacheReadTokens = prefix + firstTurn, CacheWriteTokens = 0 });
        grown.Should().BeEquivalentTo(new { CacheReadTokens = prefix + firstTurn, CacheWriteTokens = FakeChatModel.HistoryTokensOf(third) - firstTurn });
        grown.InputTokens.Should().Be(FakeChatModel.TokensOf("Care e mai vechi?"), "only the question is read at the input price");
    }

    [Fact]
    public async Task Ask_KeepsEachRequestAsItCame_EvenIfItsListChangesLater()
    {
        var model = new FakeChatModel().Answer("Nu am găsit nimic.");
        List<ChatMessage> messages = [Question("Prima întrebare")];
        List<ChatTurn> history = [new("Întrebarea de dinainte", "Răspunsul de dinainte.")];

        await model.AskAsync(new ChatRequest(FakeChatModel.DefaultId, "high", "Instrucțiuni", history, messages, [_searchTool]), CancellationToken.None);
        messages.Add(Question("Adăugat după apel"));
        history.Add(new("Adăugată după apel", "Și ea."));

        var kept = model.Calls.Should().ContainSingle().Subject;
        kept.Should().BeEquivalentTo(new { Model = FakeChatModel.DefaultId, Effort = "high", Instructions = "Instrucțiuni" });
        kept.History.Should().Equal(new ChatTurn("Întrebarea de dinainte", "Răspunsul de dinainte."));
        kept.Messages.Should().ContainSingle().Which.Should().Be(Question("Prima întrebare"));
        kept.Tools.Should().Equal(_searchTool);
    }

    [Fact]
    public async Task Ask_MoreTimesThanTheTestLinedUp_SaysSo()
    {
        var model = new FakeChatModel().Answer("Singurul răspuns.");
        await model.AskAsync(Asking(Question()), CancellationToken.None);

        var asking = () => model.AskAsync(Asking(Question()), CancellationToken.None);

        await asking.Should().ThrowAsync<InvalidOperationException>().WithMessage("*asked 2 times*only 1 replies*");
    }

    [Fact]
    public async Task Ask_CanEndCutShortOrRefused()
    {
        var model = new FakeChatModel().CutShort("Am găsit două task-uri, primul e").Refuse();

        var cut = await model.AskAsync(Asking(Question()), CancellationToken.None);
        var refused = await model.AskAsync(Asking(Question()), CancellationToken.None);

        cut.Should().BeEquivalentTo(new { End = ChatEnd.CutShort, Text = "Am găsit două task-uri, primul e" });
        refused.Should().BeEquivalentTo(new { End = ChatEnd.Refused, Text = "" });
    }

    [Fact]
    public async Task Fail_FailsEveryCallUntilRecover_AndStillKeepsTheCalls()
    {
        var model = new FakeChatModel().Answer("Primul.").Answer("După revenire.").Fail(afterCalls: 1);

        var before = await model.AskAsync(Asking(Question()), CancellationToken.None);
        var failing = () => model.AskAsync(Asking(Question()), CancellationToken.None);
        await failing.Should().ThrowAsync<ChatFailedException>();
        await failing.Should().ThrowAsync<ChatFailedException>();
        var after = await model.Recover().AskAsync(Asking(Question()), CancellationToken.None);

        before.Text.Should().Be("Primul.");
        after.Text.Should().Be("După revenire.");
        model.Calls.Should().HaveCount(4);
    }

    [Fact]
    public async Task Fail_WithAnExceptionOfTheTest_ThrowsThatOne()
    {
        var model = new FakeChatModel().Fail(new TimeoutException("too slow"));

        var asking = () => model.AskAsync(Asking(Question()), CancellationToken.None);

        await asking.Should().ThrowAsync<TimeoutException>().WithMessage("too slow");
    }

    [Fact]
    public async Task Ask_WithAToolCallLeftWithoutItsResult_IsRefused_AsTheProviderWould()
    {
        var model = new FakeChatModel().AskFor(("search_tasks", Search), ("search_tasks", Search)).Answer("Nu se ajunge aici.");
        var first = await model.AskAsync(Asking(Question()), CancellationToken.None);

        var onlyOne = () => model.AskAsync(
            Asking(Question(), new ChatMessage.FromModel(first), new ChatMessage.ToolResults([new(first.ToolCalls[0].Id, "[]")])),
            CancellationToken.None);
        var none = () => model.AskAsync(Asking(Question(), new ChatMessage.FromModel(first), Question("Altceva")), CancellationToken.None);

        await onlyOne.Should().ThrowAsync<ChatFailedException>().WithMessage("*status 400*tool results don't match*");
        await none.Should().ThrowAsync<ChatFailedException>().WithMessage("*status 400*left without its result*");
    }

    [Fact]
    public async Task Ask_WithAResultNobodyAskedFor_IsRefused()
    {
        var model = new FakeChatModel().Answer("Nu se ajunge aici.");

        var asking = () => model.AskAsync(Asking(Question(), new ChatMessage.ToolResults([new("call-9", "[]")])), CancellationToken.None);

        await asking.Should().ThrowAsync<ChatFailedException>().WithMessage("*status 400*tool results don't match*");
    }

    [Fact]
    public async Task Ask_WithAReplyGivenBackChanged_IsRefused()
    {
        var model = new FakeChatModel().AskFor(("search_tasks", Search)).Answer("Nu se ajunge aici.");
        var first = await model.AskAsync(Asking(Question()), CancellationToken.None);
        var changed = first with { Text = "Rescris de aplicație" };

        var asking = () => model.AskAsync(
            Asking(Question(), new ChatMessage.FromModel(changed), new ChatMessage.ToolResults([new(first.ToolCalls[0].Id, "[]")])),
            CancellationToken.None);

        await asking.Should().ThrowAsync<ChatFailedException>().WithMessage("*status 400*given back changed*");
    }

    // The provider ties a reply's thinking to the model that wrote it, so every round of a question goes to one model.
    [Fact]
    public async Task Ask_WithAReplyOfAnotherModel_IsRefused()
    {
        var model = new FakeChatModel().AskFor(("search_tasks", Search)).Answer("Nu se ajunge aici.");
        var first = await model.AskAsync(Asking(Question()), CancellationToken.None);

        var asking = () => model.AskAsync(
            AskingModel("claude-haiku-5-5", Question(), new ChatMessage.FromModel(first), new ChatMessage.ToolResults([new(first.ToolCalls[0].Id, "[]")])),
            CancellationToken.None);

        await asking.Should().ThrowAsync<ChatFailedException>().WithMessage("*status 400*one model was sent to another*");
    }

    [Fact]
    public async Task Ask_WithAConversationThatDoesntStartWithThePerson_OrEndsWithTheModel_IsRefused()
    {
        var model = new FakeChatModel().Answer("Un răspuns.").Answer("Nu se ajunge aici.");
        var reply = await model.AskAsync(Asking(Question()), CancellationToken.None);

        var empty = () => model.AskAsync(Asking(), CancellationToken.None);
        var endsWithTheModel = () => model.AskAsync(Asking(Question(), new ChatMessage.FromModel(reply)), CancellationToken.None);

        await empty.Should().ThrowAsync<ChatFailedException>().WithMessage("*doesn't start with the person's message*");
        await endsWithTheModel.Should().ThrowAsync<ChatFailedException>().WithMessage("*ends with the model's own reply*");
    }

    [Fact]
    public async Task Ask_WhenCancelled_Stops_WithoutKeepingTheCall()
    {
        var model = new FakeChatModel().Answer("Nu se ajunge aici.");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var asking = () => model.AskAsync(Asking(Question()), cancelled.Token);

        await asking.Should().ThrowAsync<OperationCanceledException>();
        model.Calls.Should().BeEmpty();
    }

    // SPEC section 28: read as it's written, a reply comes in the pieces lined up, and whole when none were.
    [Fact]
    public async Task Stream_GivesTheTextInThePiecesLinedUp_OrWhole_AndNothingForToolCalls()
    {
        var model = new FakeChatModel().AskFor(("search_tasks", Search)).AnswerInPieces("Da, ", "DEMO-11.").Answer("Întreg.");
        List<string> pieces = [];

        var tools = await model.StreamAsync(Asking(Question()), Listening(pieces), CancellationToken.None);
        var inPieces = await model.StreamAsync(
            Asking(Question(), new ChatMessage.FromModel(tools), new ChatMessage.ToolResults([new(tools.ToolCalls[0].Id, "[]")])),
            Listening(pieces),
            CancellationToken.None);
        var whole = await model.StreamAsync(Asking(Question("Și altceva?")), Listening(pieces), CancellationToken.None);

        tools.End.Should().Be(ChatEnd.AskedForTools);
        inPieces.Should().BeEquivalentTo(new { End = ChatEnd.Answered, Text = "Da, DEMO-11." });
        whole.Text.Should().Be("Întreg.");
        pieces.Should().Equal("Da, ", "DEMO-11.", "Întreg.");
    }

    // Held after its first piece, a reply waits for the stop, then gives what came, counted, as the provider would.
    [Fact]
    public async Task Hold_ThenStop_GivesWhatCame_AsStopped()
    {
        var model = new FakeChatModel().Hold().AnswerInPieces("PORT-12 ", "are o descriere bună.");
        using var stop = new CancellationTokenSource();
        List<string> pieces = [];

        var streaming = model.StreamAsync(Asking(Question()), new ChatListener(piece => Add(pieces, piece), stop.Token), CancellationToken.None);
        await stop.CancelAsync();
        var reply = await streaming.WaitAsync(TimeSpan.FromSeconds(10));

        pieces.Should().Equal("PORT-12 ");
        reply.Should().BeEquivalentTo(new { End = ChatEnd.Stopped, Text = "PORT-12 ", OutputTokens = FakeChatModel.TokensOf("PORT-12 ") });
        reply.ToolCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task Hold_ThenRelease_GoesOnToTheEnd()
    {
        var model = new FakeChatModel().Hold().AnswerInPieces("PORT-12 ", "are o descriere bună.");
        List<string> pieces = [];

        var streaming = model.StreamAsync(Asking(Question()), Listening(pieces), CancellationToken.None);
        model.Release();
        var reply = await streaming.WaitAsync(TimeSpan.FromSeconds(10));

        reply.Should().BeEquivalentTo(new { End = ChatEnd.Answered, Text = "PORT-12 are o descriere bună." });
        pieces.Should().Equal("PORT-12 ", "are o descriere bună.");
    }

    // Stopped before it began, a reply has nothing: the call was closed before the model wrote.
    [Fact]
    public async Task Stream_StoppedBeforeItBegan_IsStopped_WithNoText()
    {
        var model = new FakeChatModel().AskFor(("search_tasks", Search));
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        var reply = await model.StreamAsync(Asking(Question()), new ChatListener(_ => ValueTask.CompletedTask, stop.Token), CancellationToken.None);

        reply.Should().BeEquivalentTo(new { End = ChatEnd.Stopped, Text = "", OutputTokens = 0 });
        reply.ToolCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task BreakAfter_GivesThePieces_ThenFails_AndAskedWhole_FailsAtOnce()
    {
        var model = new FakeChatModel().BreakAfter("Da, ").BreakAfter("Nu.");
        List<string> pieces = [];

        var streaming = () => model.StreamAsync(Asking(Question()), Listening(pieces), CancellationToken.None);
        var asking = () => model.AskAsync(Asking(Question()), CancellationToken.None);

        await streaming.Should().ThrowAsync<ChatFailedException>().WithMessage("*middle of a reply*");
        pieces.Should().Equal("Da, ");
        await asking.Should().ThrowAsync<ChatFailedException>().WithMessage("*middle of a reply*");
    }

    private static ChatListener Listening(List<string> pieces) => new(piece => Add(pieces, piece), CancellationToken.None);

    private static ValueTask Add(List<string> pieces, string piece)
    {
        pieces.Add(piece);
        return ValueTask.CompletedTask;
    }
}
