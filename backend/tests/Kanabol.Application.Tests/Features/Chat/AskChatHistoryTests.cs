using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Search.Commands.EmbedTasks;
using Kanabol.Application.Features.Tasks;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 26.7: in a started conversation the model gets its last 5 questions with their answers, oldest first,
/// before the new question, the same at every round; a question without text takes its place among them and doesn't
/// go, a cut answer goes with its start. A new conversation, or another one, sends nothing. The history goes under
/// the same aliases as the rest of the request, numbered from its start, and a key only the history names is no
/// source. The log counts the questions, never their text. On a real PostgreSQL, against the fake models.
/// </summary>
public sealed class AskChatHistoryTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const string Query = "raport lunar";
    private const string Search = """{"query":"raport lunar"}""";

    private static readonly DateTimeOffset _now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly float[] _east = [1f, 0f];

    private readonly FakeEmbeddingModel _embeddings = new();
    private readonly FakeChatModel _chat = new();
    private User? _owner;
    private int _asked;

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
            options.MaxToolRounds = 1;
        });
        services.AddSingleton<IEmbeddingModel>(_embeddings);
        services.AddSingleton<IChatModel>(_chat);
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _embeddings.Give(Query, _east);
    }

    /// <summary>Each question a minute after the one before, so their order is the order they were asked in.</summary>
    private async Task<Result<ChatAnswerDto>> Ask(string question, Guid? conversationId = null)
    {
        Clock.UtcNow.Returns(_now.AddMinutes(_asked++));
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<AskChatCommand, ChatAnswerDto>>()
            .Handle(new AskChatCommand(question, false, conversationId), CancellationToken.None);
    }

    private async Task<ChatAnswerDto> Answer(string question, Guid? conversationId = null)
    {
        var result = await Ask(question, conversationId);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private async Task<Project> AProject()
    {
        _owner ??= await CreateUserNamed("Maria Stan", "owner@example.com");
        var project = await CreateProject(builder => builder.WithKey("SUP").WithName("Suport").OwnedBy(_owner));
        SignIn(_owner);
        return project;
    }

    private async Task<TaskItemDto> AMonthlyReport(Project project)
    {
        const string title = "Raport lunar pentru client";
        _embeddings.Give(title, _east);
        var result = await Create(NewTask(project, title));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        await using var scope = NewScope();
        var embedded = await scope.ServiceProvider.GetRequiredService<ICommandHandler<EmbedTasksCommand, EmbeddedTasks>>()
            .Handle(new EmbedTasksCommand(64), CancellationToken.None);
        embedded.IsSuccess.Should().BeTrue(embedded.IsFailure ? embedded.Error.ToString() : "");
        return result.Value;
    }

    [Fact]
    public async Task Handle_InAStartedConversation_SendsItsLastFiveQuestionsWithTheirAnswers_OldestFirst_BeforeTheQuestion()
    {
        await AProject();
        var conversationId = (await AConversationOf(7)).ConversationId;
        _chat.Answer("Al optulea.");

        await Answer("Întrebarea 8", conversationId);

        var call = _chat.Calls[^1];
        call.History.Should().Equal(
            new ChatTurn("Întrebarea 3", "Răspunsul 3."),
            new ChatTurn("Întrebarea 4", "Răspunsul 4."),
            new ChatTurn("Întrebarea 5", "Răspunsul 5."),
            new ChatTurn("Întrebarea 6", "Răspunsul 6."),
            new ChatTurn("Întrebarea 7", "Răspunsul 7."));
        call.Messages.Should().Equal(new ChatMessage.FromPerson("Întrebarea 8"));
        AskChatCommandHandler.HistoryQuestions.Should().Be(5);
    }

    [Fact]
    public async Task Handle_ANewConversation_SendsNoHistory_NorDoesAnotherOne()
    {
        await AProject();
        var first = await AConversationOf(2);
        _chat.Answer("Altă conversație.").Answer("Tot cealaltă.");

        var other = await Answer("Prima din a doua");
        await Answer("A doua din a doua", other.ConversationId);

        other.ConversationId.Should().NotBe(first.ConversationId);
        _chat.Calls[^2].History.Should().BeEmpty("a new conversation starts from nothing");
        _chat.Calls[^1].History.Should().Equal(new ChatTurn("Prima din a doua", "Altă conversație."));
    }

    // A refusal and a round limit have no text: each still counts among the last five, and doesn't go.
    [Fact]
    public async Task Handle_AQuestionWithoutText_TakesItsPlaceAmongTheLastFive_AndACutAnswerGoesWithItsStart()
    {
        var project = await AProject();
        await AMonthlyReport(project);
        _chat.Answer("Unu.").Refuse().AskFor((SearchTasksTool.Name, Search)).AskFor((SearchTasksTool.Name, Search))
            .CutShort("Începutul răspunsului").Answer("Cinci.").Answer("Șase.").Answer("Șapte.");
        var conversationId = (await Answer("Q1")).ConversationId;
        foreach (var question in new[] { "Q2", "Q3", "Q4", "Q5", "Q6" })
        {
            await Answer(question, conversationId);
        }

        await Answer("Q7", conversationId);

        _chat.Calls[^1].History.Should().Equal(
            new ChatTurn("Q4", "Începutul răspunsului"),
            new ChatTurn("Q5", "Cinci."),
            new ChatTurn("Q6", "Șase."));
    }

    [Fact]
    public async Task Handle_EveryRoundOfTheQuestion_CarriesTheSameHistory()
    {
        var project = await AProject();
        var report = await AMonthlyReport(project);
        _chat.Answer("Prima.").AskFor((SearchTasksTool.Name, Search)).Answer($"Da: {report.Key}.");
        var conversationId = (await Answer("Prima întrebare")).ConversationId;

        await Answer("Avem un raport lunar?", conversationId);

        _chat.Calls.Should().HaveCount(3);
        _chat.Calls.Skip(1).Should().OnlyContain(call => call.History.SequenceEqual(new[] { new ChatTurn("Prima întrebare", "Prima.") }));
    }

    // SPEC sections 22.3 and 26.7: saved with the names, sent with the aliases, numbered from the history's start.
    [Fact]
    public async Task Handle_TheHistory_GoesUnderTheAliases_NumberedFromItsStart()
    {
        await AProject();
        await CreateUserNamed("Ion Pop", "ion@example.com");
        SignIn(_owner!);
        _chat.Answer("Om-1 lucrează la Suport.").Answer("Om-2 n-are task-uri.");
        var first = await Answer("La ce lucrează Maria Stan?");

        var second = await Answer("Și Ion Pop?", first.ConversationId);

        var call = _chat.Calls[^1];
        call.History.Should().Equal(new ChatTurn("La ce lucrează Om-1?", "Om-1 lucrează la Suport."));
        call.Messages.Should().Equal(new ChatMessage.FromPerson("Și Om-2?"));
        second.Text.Should().Be("Ion Pop n-are task-uri.");
    }

    // SPEC section 26.7: a source is a task this question's tools gave; a key the model took from the history isn't one.
    [Fact]
    public async Task Handle_AKeyOnlyTheHistoryNames_IsNoSource()
    {
        var project = await AProject();
        var report = await AMonthlyReport(project);
        _chat.AskFor((SearchTasksTool.Name, Search)).Answer($"Da: {report.Key}.").Answer($"Tot {report.Key}.");
        var first = await Answer("Avem un raport lunar?");

        var second = await Answer("Care era?", first.ConversationId);

        first.Sources.Should().ContainSingle().Which.Key.Should().Be(report.Key);
        _chat.Calls[^1].History.Should().Equal(new ChatTurn("Avem un raport lunar?", $"Da: {report.Key}."));
        second.Sources.Should().BeEmpty("no tool of this question gave the task");
    }

    [Fact]
    public async Task Handle_LogsHowManyEarlierQuestionsWent_NeverTheirText()
    {
        await AProject();
        var conversationId = (await AConversationOf(2)).ConversationId;
        _chat.Answer("Al treilea.");

        await Answer("Întrebarea 3", conversationId);

        Logs.Entries.Should().Contain(entry => entry.Message.Contains("after 2 earlier questions;", StringComparison.Ordinal));
        Logs.Entries.Should().NotContain(entry => entry.Message.Contains("Răspunsul", StringComparison.Ordinal)
            || entry.Message.Contains("Întrebarea", StringComparison.Ordinal));
    }

    /// <summary>A conversation of this many questions, each answered "Răspunsul N.", the last answer given back.</summary>
    private async Task<ChatAnswerDto> AConversationOf(int questions)
    {
        for (var n = 1; n <= questions; n++)
        {
            _chat.Answer($"Răspunsul {n}.");
        }

        var last = await Answer("Întrebarea 1");
        for (var n = 2; n <= questions; n++)
        {
            last = await Answer($"Întrebarea {n}", last.ConversationId);
        }

        return last;
    }
}
