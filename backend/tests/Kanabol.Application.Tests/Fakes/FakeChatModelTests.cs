using Kanabol.Application.Abstractions;
using Kanabol.Tests.Shared.Fakes;

namespace Kanabol.Application.Tests.Fakes;

/// <summary>
/// The fake chat model the other tests lean on (SPEC section 20.6): it gives the replies a test lined up, in
/// order; it keeps each request; its tokens grow with the conversation; told to, it keeps the instructions and the
/// tools in a prompt cache, as the provider does (section 23.7); it fails on demand, then recovers; and it refuses
/// what the provider refuses: a reply given back changed, a tool call without its result, a result nobody asked for.
/// </summary>
public sealed class FakeChatModelTests
{
    private const string Search = """{"query":"Resetare parola"}""";

    private static readonly ChatTool _searchTool = new("search_tasks", "Caută task-uri după înțeles.", """{"type":"object"}""");

    private static ChatRequest Asking(params ChatMessage[] messages) =>
        new("Răspunzi doar din ce întorc uneltele.", messages, [_searchTool]);

    private static ChatMessage.FromPerson Question(string text = "Avem un task despre parole?") => new(text);

    [Fact]
    public async Task Ask_GivesTheRepliesInTheOrderTheTestLinedThemUp()
    {
        var model = new FakeChatModel().AskFor(("search_tasks", Search)).Answer("Da, DEMO-11.");

        var first = await model.AskAsync(Asking(Question()), CancellationToken.None);
        var second = await model.AskAsync(
            Asking(Question(), new ChatMessage.FromModel(first), new ChatMessage.ToolResults([new(first.ToolCalls[0].Id, "[]")])),
            CancellationToken.None);

        first.Should().BeEquivalentTo(new { End = ChatEnd.AskedForTools, Text = "", Model = FakeChatModel.DefaultName });
        first.ToolCalls.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Name = "search_tasks", Arguments = Search });
        second.Should().BeEquivalentTo(new { End = ChatEnd.Answered, Text = "Da, DEMO-11." });
        second.ToolCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task Ask_ForSeveralToolsAtOnce_GivesEachCallItsOwnId()
    {
        var model = new FakeChatModel("the-model").AskFor(("search_tasks", Search), ("search_tasks", """{"query":"Cont blocat"}"""));

        var reply = await model.AskAsync(Asking(Question()), CancellationToken.None);

        reply.ToolCalls.Should().HaveCount(2);
        reply.ToolCalls.Select(call => call.Id).Should().OnlyHaveUniqueItems();
        reply.Model.Should().Be("the-model");
        model.Name.Should().Be("the-model");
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
        var tomorrow = new ChatRequest("Răspunzi doar din ce întorc uneltele. Azi e 2026-12-03.", [Question()], [_searchTool]);

        var reply = await model.AskAsync(tomorrow, CancellationToken.None);

        reply.Should().BeEquivalentTo(new { CacheWriteTokens = FakeChatModel.PrefixTokensOf(tomorrow), CacheReadTokens = 0 });
    }

    [Fact]
    public async Task Ask_KeepsEachRequestAsItCame_EvenIfItsListChangesLater()
    {
        var model = new FakeChatModel().Answer("Nu am găsit nimic.");
        List<ChatMessage> messages = [Question("Prima întrebare")];

        await model.AskAsync(new ChatRequest("Instrucțiuni", messages, [_searchTool]), CancellationToken.None);
        messages.Add(Question("Adăugat după apel"));

        var kept = model.Calls.Should().ContainSingle().Subject;
        kept.Instructions.Should().Be("Instrucțiuni");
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
}
