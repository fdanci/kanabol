using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Chat;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 28, in the tool loop: with a listener the answer flows. The listener hears the start with the
/// answer's id, then each piece of text with the names and no alias cut in two, and is told to drop text that came
/// before a call for tools. The stop, read before each call and closing the call under way, saves what came as
/// Stopped, with the calls' cost; a failure in the middle saves nothing, as before. On a real PostgreSQL, against
/// the fake models.
/// </summary>
public sealed class AskChatFlowTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const string Query = "raport lunar";
    private const string Search = """{"query":"raport lunar"}""";
    private const string Started = "started";
    private const string Reset = "reset";

    private static readonly DateTimeOffset _now = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeEmbeddingModel _embeddings = new();
    private readonly FakeChatModel _chat = new();
    private User _owner = null!;

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.Configure<EmbeddingsOptions>(options =>
        {
            options.Enabled = true;
            options.Model = FakeEmbeddingModel.DefaultName;
            options.UsdPerMillionTokens = FakeEmbeddingModel.UsdPerMillionTokens;
        });
        services.Configure<ChatOptions>(options =>
        {
            options.Enabled = true;
            options.Models = [FakeChatModel.Model()];
            options.MonthlyLimitUsd = FakeChatModel.MonthlyLimitUsd;
            options.MaxToolRounds = 2;
        });
        services.AddSingleton<IEmbeddingModel>(_embeddings);
        services.AddSingleton<IChatModel>(_chat);
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _embeddings.Give(Query, [1f, 0f]);
        Clock.UtcNow.Returns(_now);
        _owner = await CreateUserNamed("Maria Stan", "owner@example.com");
        SignIn(_owner);
    }

    /// <summary>The question asked with a listener; stopping, when given, says on what the listener stops it.</summary>
    private async Task<(Result<ChatAnswerDto> Result, Listener Heard)> Flow(string question, Func<string, bool>? stopAt = null, Guid? conversationId = null)
    {
        await using var scope = NewScope();
        var heard = new Listener(scope.ServiceProvider.GetRequiredService<ChatAnswers>(), _owner.Id, stopAt);
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<AskChatCommand, ChatAnswerDto>>()
            .Handle(new AskChatCommand(question, ConversationId: conversationId) { Listener = heard }, CancellationToken.None);
        return (result, heard);
    }

    private async Task<int> FlowingNow()
    {
        await using var scope = NewScope();
        return scope.ServiceProvider.GetRequiredService<ChatAnswers>().Count;
    }

    [Fact]
    public async Task Handle_WithAListener_GivesTheTextInPieces_WithTheNames_NoAliasCutInTwo()
    {
        _chat.AnswerInPieces("Da, O", "m-1 are un raport cu Om-", "1");

        var (result, heard) = await Flow("Ce face Maria Stan?");

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        heard.Events.Should().Equal(Started, "Da, ", "Maria Stan are un raport cu ", "Maria Stan");
        result.Value.Text.Should().Be("Da, Maria Stan are un raport cu Maria Stan");
        result.Value.Outcome.Should().Be(ChatOutcome.Answered);
        heard.AnswerId.Should().NotBeEmpty();
        _chat.Calls.Should().ContainSingle().Which.Messages.Should().Equal(new ChatMessage.FromPerson("Ce face Om-1?"));
        (await FlowingNow()).Should().Be(0, "the answer leaves ChatAnswers once it has ended");
    }

    // SPEC section 28.1: text that came before a call for tools isn't the answer.
    [Fact]
    public async Task Handle_WithAListener_WhenTextComesBeforeACallForTools_TellsItToDropIt()
    {
        _chat.SayThenAskFor("Caut întâi.", (SearchTasksTool.Name, Search)).AnswerInPieces("Nu am ", "găsit.");

        var (result, heard) = await Flow("Avem un raport lunar?");

        heard.Events.Should().Equal(Started, "Caut întâi.", Reset, "Nu am ", "găsit.");
        result.Value.Text.Should().Be("Nu am găsit.");
        result.Value.Searches.Should().ContainSingle();
    }

    // SPEC section 28.3: what came stays, with what its call read and wrote.
    [Fact]
    public async Task Handle_StoppedAfterTheFirstPiece_SavesWhatCame_AsStopped_WithItsCallsCost()
    {
        _chat.AnswerInPieces("Primul rând. ", "Al doilea rând.");

        var (result, heard) = await Flow("Ce s-a întâmplat ieri?", stopAt: text => text == "Primul rând. ");

        result.Value.Should().BeEquivalentTo(new { Text = "Primul rând. ", Outcome = ChatOutcome.Stopped });
        heard.Events.Should().Equal(Started, "Primul rând. ");
        await using var db = Postgres.CreateContext();
        var call = await db.ChatCalls.SingleAsync();
        call.OutputTokens.Should().Be(FakeChatModel.TokensOf("Primul rând. "), "what was written until the stop is paid");
        var saved = await db.ChatQuestions.SingleAsync();
        saved.Should().BeEquivalentTo(new { Answer = "Primul rând. ", Outcome = ChatOutcome.Stopped, CostUsd = call.CostUsd });
    }

    // SPEC section 26.7: a stopped answer goes on as history with its text, as a cut one.
    [Fact]
    public async Task Handle_AfterAStoppedAnswer_SendsItsTextAsHistory()
    {
        _chat.AnswerInPieces("Primul rând. ", "Al doilea rând.").Answer("Bine.");
        var (stopped, _) = await Flow("Ce s-a întâmplat ieri?", stopAt: text => text == "Primul rând. ");

        await Flow("Și azi?", conversationId: stopped.Value.ConversationId);

        _chat.Calls[^1].History.Should().Equal(new ChatTurn("Ce s-a întâmplat ieri?", "Primul rând. "));
    }

    [Fact]
    public async Task Handle_StoppedBeforeAnyText_CallsNoModel_AndSavesTheQuestionWithoutText()
    {
        _chat.Answer("Nu ajunge aici.");

        var (result, heard) = await Flow("Ce s-a întâmplat ieri?", stopAt: text => text == Started);

        result.Value.Should().BeEquivalentTo(new { Text = "", Outcome = ChatOutcome.Stopped });
        heard.Events.Should().Equal(Started);
        _chat.Calls.Should().BeEmpty("the stop is read before each call");
        await using var db = Postgres.CreateContext();
        (await db.ChatCalls.CountAsync()).Should().Be(0);
        (await db.ChatQuestions.SingleAsync()).Should().BeEquivalentTo(new { Answer = "", Outcome = ChatOutcome.Stopped, CostUsd = 0m });
    }

    // SPEC section 28.5: as before the answer flowed, the text that came is no answer, and nothing is saved.
    [Fact]
    public async Task Handle_WhenTheModelBreaksInTheMiddle_FailsAsBefore_AndSavesNothing()
    {
        _chat.BreakAfter("Da, ", "avem");

        var (result, heard) = await Flow("Avem un raport lunar?");

        result.Error.Should().Be(ChatErrors.ModelFailed);
        heard.Events.Should().Equal(Started, "Da, ", "avem");
        await using var db = Postgres.CreateContext();
        (await db.ChatQuestions.CountAsync()).Should().Be(0);
        (await FlowingNow()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WithAListener_LogsHowManyPiecesAndWhenTheFirstCame_NeverTheText()
    {
        _chat.AnswerInPieces("Un text ", "de spus.");

        await Flow("Ce face Maria Stan?");

        Logs.Entries.Should().Contain(entry => entry.Message.StartsWith("The chat's answer flowed in 2 pieces", StringComparison.Ordinal));
        Logs.Entries.Should().Contain(entry => entry.Message.StartsWith("The chat ended as Answered", StringComparison.Ordinal));
        Logs.Entries.Should().NotContain(entry => entry.Message.Contains("de spus", StringComparison.Ordinal) || entry.Message.Contains("Maria", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Handle_WithoutAListener_AsksForTheWholeReply_AsBefore()
    {
        _chat.AnswerInPieces("Da, ", "întreg.");
        await using var scope = NewScope();

        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<AskChatCommand, ChatAnswerDto>>()
            .Handle(new AskChatCommand("Avem un raport lunar?"), CancellationToken.None);

        result.Value.Text.Should().Be("Da, întreg.");
        (await FlowingNow()).Should().Be(0, "an answer that doesn't flow has no id to stop it by");
    }

    /// <summary>What the listener heard, in order: started, each piece, reset; it stops the answer on the event stopAt names.</summary>
    private sealed class Listener(ChatAnswers answers, Guid asker, Func<string, bool>? stopAt) : IChatAnswerListener
    {
        public List<string> Events { get; } = [];

        public Guid AnswerId { get; private set; }

        public Task StartedAsync(Guid answerId)
        {
            AnswerId = answerId;
            return Heard(Started);
        }

        public Task WrittenAsync(string text) => Heard(text);

        public Task WithdrawnAsync() => Heard(Reset);

        private Task Heard(string heard)
        {
            Events.Add(heard);
            if (stopAt?.Invoke(heard) == true)
            {
                answers.Stop(asker, AnswerId).Should().BeTrue("the asker stops an answer of their own");
            }

            return Task.CompletedTask;
        }
    }
}
