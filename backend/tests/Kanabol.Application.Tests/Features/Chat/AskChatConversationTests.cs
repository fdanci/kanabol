using System.Text.Json;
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
using Kanabol.Domain.Chat;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Search;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 23.1, in the tool loop: an answered question is saved, however it ended, with what its asker got
/// back and the names, never the aliases, into the asker's conversation named or into a new one, which takes its
/// title from it. The model still gets the question alone. Someone else's conversation reads as one that doesn't
/// exist, before any call to a model; a failure saves nothing, and the calls already paid stay. On a real
/// PostgreSQL, against the fake models.
/// </summary>
public sealed class AskChatConversationTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const string Query = "raport lunar";
    private const string Search = """{"query":"raport lunar"}""";

    private static readonly DateTimeOffset _now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly float[] _east = [1f, 0f];

    private readonly FakeEmbeddingModel _embeddings = new();
    private readonly FakeChatModel _chat = new();
    private User? _owner;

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
            options.Model = FakeChatModel.DefaultName;
            options.InputUsdPerMillionTokens = FakeChatModel.InputUsdPerMillionTokens;
            options.OutputUsdPerMillionTokens = FakeChatModel.OutputUsdPerMillionTokens;
            options.CacheWriteUsdPerMillionTokens = FakeChatModel.CacheWriteUsdPerMillionTokens;
            options.CacheReadUsdPerMillionTokens = FakeChatModel.CacheReadUsdPerMillionTokens;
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
        Clock.UtcNow.Returns(_now);
    }

    private async Task<Result<ChatAnswerDto>> Ask(string question, Guid? conversationId = null, bool includeArchived = false)
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<AskChatCommand, ChatAnswerDto>>()
            .Handle(new AskChatCommand(question, includeArchived, conversationId), CancellationToken.None);
    }

    private async Task<ChatAnswerDto> Answer(string question, Guid? conversationId = null, bool includeArchived = false)
    {
        var result = await Ask(question, conversationId, includeArchived);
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

    private async Task<TaskItemDto> ATask(Project project, string title)
    {
        _embeddings.Give(title, _east);
        var result = await Create(NewTask(project, title));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private async Task Embed()
    {
        await using var scope = NewScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<EmbedTasksCommand, EmbeddedTasks>>()
            .Handle(new EmbedTasksCommand(64), CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
    }

    private async Task<List<ChatConversation>> Conversations()
    {
        await using var db = Postgres.CreateContext();
        return await db.ChatConversations.Include(conversation => conversation.Questions).OrderBy(conversation => conversation.StartedAt).ToListAsync();
    }

    private static List<T> Read<T>(string json) => JsonSerializer.Deserialize<List<T>>(json, JsonSerializerOptions.Web)!;

    [Fact]
    public async Task Handle_WithoutAConversation_StartsOne_WithTheQuestionAndAllItsAskerGot()
    {
        var project = await AProject();
        var monthly = await ATask(project, "Raport lunar pentru client");
        await Embed();
        _chat.AskFor((SearchTasksTool.Name, Search)).Answer($"Da: {monthly.Key}.");

        var answer = await Answer("Avem un raport lunar?", includeArchived: true);

        var conversation = (await Conversations()).Should().ContainSingle().Subject;
        answer.ConversationId.Should().Be(conversation.Id);
        conversation.Should().BeEquivalentTo(new { UserId = _owner!.Id, Title = "Avem un raport lunar?", StartedAt = _now, LastAskedAt = _now });
        var saved = conversation.Questions.Should().ContainSingle().Subject;
        saved.Should().BeEquivalentTo(new
        {
            Question = "Avem un raport lunar?",
            IncludeArchived = true,
            Answer = $"Da: {monthly.Key}.",
            Outcome = ChatOutcome.Answered,
            SearchTokens = answer.Tokens.Search,
            InputTokens = answer.Tokens.Input,
            OutputTokens = answer.Tokens.Output,
            AskedAt = _now,
        });
        Read<ChatSourceDto>(saved.Sources).Should().Equal(answer.Sources);
        Read<ChatSearchDto>(saved.Searches).Should().Equal(answer.Searches);
        Read<ChatFiguresDto>(saved.Figures).Should().Equal(answer.Figures);
        answer.Sources.Should().ContainSingle().Which.Key.Should().Be(monthly.Key);
    }

    [Fact]
    public async Task Handle_WithTheAskersConversation_AddsTheQuestionToIt_AndTheModelStillGetsItAlone()
    {
        await AProject();
        _chat.Answer("Primul răspuns.").Answer("Al doilea răspuns.");
        var first = await Answer("Prima întrebare");
        Clock.UtcNow.Returns(_now.AddMinutes(4));

        var second = await Answer("A doua întrebare", first.ConversationId);

        second.ConversationId.Should().Be(first.ConversationId);
        var conversation = (await Conversations()).Should().ContainSingle().Subject;
        conversation.Questions.OrderBy(question => question.AskedAt).Select(question => (question.Question, question.Answer))
            .Should().Equal(("Prima întrebare", "Primul răspuns."), ("A doua întrebare", "Al doilea răspuns."));
        conversation.Should().BeEquivalentTo(new { Title = "Prima întrebare", StartedAt = _now, LastAskedAt = _now.AddMinutes(4) });
        _chat.Calls[1].Messages.Should().Equal(new ChatMessage.FromPerson("A doua întrebare"));
    }

    [Fact]
    public async Task Handle_WithSomeoneElsesConversation_IsNotFound_BeforeAnyCallToAModel()
    {
        await AProject();
        _chat.Answer("Al proprietarului.");
        var theirs = await Answer("Întrebarea lui");
        var other = await CreateUserNamed("Dan Ionescu", "dan@example.com");
        SignIn(other);

        var result = await Ask("Ce a întrebat?", theirs.ConversationId);

        result.Error.Should().Be(ChatErrors.ConversationNotFound);
        _chat.Calls.Should().ContainSingle("only the owner's question reached the model");
        var conversation = (await Conversations()).Should().ContainSingle().Subject;
        conversation.Questions.Should().ContainSingle();
        await using var db = Postgres.CreateContext();
        (await db.ChatCalls.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_WithAConversationThatDoesntExist_IsTheSameNotFound()
    {
        await AProject();

        var result = await Ask("Întrebare", Guid.CreateVersion7());

        result.Error.Should().Be(ChatErrors.ConversationNotFound);
        _chat.Calls.Should().BeEmpty();
        (await Conversations()).Should().BeEmpty();
    }

    // The outcomes without a text are answers too, and are saved (SPEC section 23.1).
    [Fact]
    public async Task Handle_EndedWithoutAText_IsSavedAsItEnded()
    {
        await AProject();
        _chat.AskFor((SearchTasksTool.Name, Search)).AskFor((SearchTasksTool.Name, Search));
        var limited = await Answer("Caută tot");
        _chat.Refuse();

        var refused = await Answer("Altceva", limited.ConversationId);

        limited.Outcome.Should().Be(ChatOutcome.RoundLimit);
        refused.Outcome.Should().Be(ChatOutcome.Refused);
        var questions = (await Conversations()).Should().ContainSingle().Subject.Questions;
        questions.Select(question => (question.Outcome, question.Answer)).Should().BeEquivalentTo(
            new[] { (ChatOutcome.RoundLimit, ""), (ChatOutcome.Refused, "") });
        Read<ChatSearchDto>(questions.Single(question => question.Outcome == ChatOutcome.RoundLimit).Searches).Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenTheModelFails_SavesNothing_AndKeepsTheCallsAlreadyPaid()
    {
        await AProject();
        _chat.AskFor((SearchTasksTool.Name, Search)).Fail(afterCalls: 1);

        var result = await Ask("Avem un raport lunar?");

        result.Error.Should().Be(ChatErrors.ModelFailed);
        (await Conversations()).Should().BeEmpty();
        await using var db = Postgres.CreateContext();
        (await db.ChatCalls.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_WhenTheModelFails_InAConversation_LeavesItAsItWas()
    {
        await AProject();
        _chat.Answer("Primul răspuns.").Fail(afterCalls: 1);
        var first = await Answer("Prima întrebare");
        Clock.UtcNow.Returns(_now.AddMinutes(4));

        var result = await Ask("A doua întrebare", first.ConversationId);

        result.Error.Should().Be(ChatErrors.ModelFailed);
        var conversation = (await Conversations()).Should().ContainSingle().Subject;
        conversation.Questions.Should().ContainSingle();
        conversation.LastAskedAt.Should().Be(_now);
    }

    [Fact]
    public async Task Handle_WhenASearchCantRun_SavesNothing()
    {
        await AProject();
        _chat.AskFor((SearchTasksTool.Name, Search)).Answer("Nu se ajunge aici.");
        _embeddings.Fail();

        var result = await Ask("Avem un raport lunar?");

        result.Error.Should().Be(SearchErrors.ModelFailed);
        (await Conversations()).Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WithTheChatOff_SavesNothing()
    {
        await AProject();
        await using var scope = NewScope();
        scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ChatOptions>>().Value.Enabled = false;
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<AskChatCommand, ChatAnswerDto>>()
            .Handle(new AskChatCommand("Întrebare"), CancellationToken.None);

        result.Error.Should().Be(ChatErrors.TurnedOff);
        (await Conversations()).Should().BeEmpty();
    }

    // SPEC section 23.1: what the asker got, with the names; the aliases stay between the loop and the model.
    [Fact]
    public async Task Handle_SavesTheNames_NeverTheAliases()
    {
        await AProject();
        _chat.Answer("Om-1 n-are task-uri în Suport.");

        var answer = await Answer("La ce lucrează Maria Stan?");

        _chat.Calls[0].Messages.Should().Equal(new ChatMessage.FromPerson("La ce lucrează Om-1?"));
        answer.Text.Should().Be("Maria Stan n-are task-uri în Suport.");
        var conversation = (await Conversations()).Should().ContainSingle().Subject;
        conversation.Title.Should().Be("La ce lucrează Maria Stan?");
        conversation.Questions.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Question = "La ce lucrează Maria Stan?",
            Answer = "Maria Stan n-are task-uri în Suport.",
        });
    }

    // SPEC section 23.2: the question keeps the sum of what its calls cost, the chat model's and its searches', at
    // the prices in the configuration; the rows stay as they were, with nothing that points to the question.
    [Fact]
    public async Task Handle_SavesWhatTheQuestionCost_AsTheSumOfItsCallsRows()
    {
        var project = await AProject();
        await ATask(project, "Raport lunar pentru client");
        await Embed();
        _chat.AskFor((SearchTasksTool.Name, Search)).Answer("Da.");

        var answer = await Answer("Avem un raport lunar?");

        await using var db = Postgres.CreateContext();
        var chat = await db.ChatCalls.SumAsync(call => call.CostUsd);
        var searches = await db.EmbeddingCalls.Where(call => call.Purpose == EmbeddingPurpose.Search).SumAsync(call => call.CostUsd);
        var saved = await db.ChatQuestions.SingleAsync();
        answer.Tokens.Search.Should().BeGreaterThan(0, "the search's cost has to be in the sum to be checked");
        saved.CostUsd.Should().Be(chat + searches).And.BeGreaterThan(0m);
        saved.CostUsd.Should().Be(
            ((answer.Tokens.Input * FakeChatModel.InputUsdPerMillionTokens)
                + (answer.Tokens.Output * FakeChatModel.OutputUsdPerMillionTokens)
                + (answer.Tokens.Search * FakeEmbeddingModel.UsdPerMillionTokens))
            / 1_000_000m);
    }

    // Each question keeps only its own calls: the second, answered without a search, costs only its chat call.
    [Fact]
    public async Task Handle_TwoQuestions_EachKeepsWhatItsOwnCallsCost()
    {
        var project = await AProject();
        await ATask(project, "Raport lunar pentru client");
        await Embed();
        _chat.AskFor((SearchTasksTool.Name, Search)).Answer("Da.").Answer("Cu plăcere.");
        var first = await Answer("Avem un raport lunar?");
        Clock.UtcNow.Returns(_now.AddMinutes(4));

        await Answer("Mulțumesc", first.ConversationId);

        await using var db = Postgres.CreateContext();
        var questions = await db.ChatQuestions.OrderBy(question => question.AskedAt).ToListAsync();
        var firstCalls = await db.ChatCalls.Where(call => call.CalledAt == _now).ToListAsync();
        var secondCall = await db.ChatCalls.SingleAsync(call => call.CalledAt == _now.AddMinutes(4));
        var search = await db.EmbeddingCalls.SingleAsync(call => call.Purpose == EmbeddingPurpose.Search);
        firstCalls.Should().HaveCount(2);
        questions.Should().HaveCount(2);
        questions[0].CostUsd.Should().Be(firstCalls.Sum(call => call.CostUsd) + search.CostUsd);
        questions[1].CostUsd.Should().Be(secondCall.CostUsd).And.BeGreaterThan(0m);
    }

    [Fact]
    public async Task Handle_TwoQuestionsWithoutAConversation_StartTwo()
    {
        await AProject();
        _chat.Answer("Unu.").Answer("Doi.");

        var first = await Answer("Prima");
        var second = await Answer("A doua");

        second.ConversationId.Should().NotBe(first.ConversationId);
        (await Conversations()).Select(conversation => conversation.Title).Should().BeEquivalentTo("Prima", "A doua");
    }
}
