using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Search.Commands.EmbedTasks;
using Kanabol.Application.Features.Search.Commands.SearchTasks;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Chat;
using Kanabol.Domain.Search;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC section 23.5: once the current calendar month's calls to the models cost Chat:MonthlyLimitUsd or more, the
/// chat refuses a question with 409 Chat.MonthlyLimitReached, before any call to a model and without saving anything.
/// The month is the one of the work schedule's clock (Europe/Bucharest here, +02:00 in winter), and every call with a
/// cost counts: the chat's, the searches' and the vectorization's. A question started under the limit runs to its end,
/// and the vectorization and the trial search go on over it. On a real PostgreSQL, against the fake models.
/// </summary>
public sealed class AskChatMonthlyLimitTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const decimal Limit = 1m;
    private const string Question = "Avem vreun task despre raportul lunar?";
    private const string Search = """{"query":"raport lunar"}""";

    private static readonly DateTimeOffset _now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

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
            options.MonthlyLimitUsd = Limit;
            options.MaxToolRounds = 1;
        });
        services.AddSingleton<IEmbeddingModel>(_embeddings);
        services.AddSingleton<IChatModel>(_chat);
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        Clock.UtcNow.Returns(_now);
        _owner = await CreateUser("owner@example.com");
        SignIn(_owner);
    }

    private static DateTimeOffset Utc(int month, int day, int hour, int minute) => new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    private static ChatCall Chat(DateTimeOffset at, decimal cost) => new("claude-opus-5-5", 3400, 100, 0, 0, cost, at);

    private static EmbeddingCall Embedding(EmbeddingPurpose purpose, DateTimeOffset at, decimal cost) =>
        new(purpose, "text-embedding-3-small", 1, 12, cost, at);

    private async Task Written(params object[] calls)
    {
        await using var db = Postgres.CreateContext();
        db.AddRange(calls);
        await db.SaveChangesAsync();
    }

    private async Task<Result<ChatAnswerDto>> Ask(Guid? conversationId = null)
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<AskChatCommand, ChatAnswerDto>>()
            .Handle(new AskChatCommand(Question, ConversationId: conversationId), CancellationToken.None);
    }

    private async Task<ChatAnswerDto> Answered()
    {
        var result = await Ask();
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private async Task<(int Chat, int Embedding, int Conversations, int Questions)> Rows()
    {
        await using var db = Postgres.CreateContext();
        return (await db.ChatCalls.CountAsync(), await db.EmbeddingCalls.CountAsync(), await db.ChatConversations.CountAsync(), await db.ChatQuestions.CountAsync());
    }

    private async Task<decimal> SpentThisMonth()
    {
        await using var scope = NewScope();
        return (await scope.ServiceProvider.GetRequiredService<ChatMonthlyLimit>().ReadAsync(CancellationToken.None)).CostUsd;
    }

    [Fact]
    public async Task Handle_WhenTheChatTheSearchesAndTheVectorizationReachTheLimit_IsRefused_BeforeAnyModel_AndSavesNothing()
    {
        await Written(
            Chat(Utc(12, 1, 9, 0), 0.5m),
            Embedding(EmbeddingPurpose.Search, Utc(12, 1, 9, 0), 0.2m),
            Embedding(EmbeddingPurpose.Vectorization, Utc(12, 2, 9, 0), 0.3m));
        _chat.Answer("Nu.");

        var result = await Ask();

        result.Error.Should().Be(ChatErrors.MonthlyLimitReached);
        _chat.Calls.Should().BeEmpty();
        _embeddings.Calls.Should().BeEmpty();
        (await Rows()).Should().Be((1, 2, 0, 0));
    }

    [Fact]
    public async Task Handle_JustUnderTheLimit_Answers()
    {
        await Written(
            Chat(Utc(12, 1, 9, 0), 0.5m),
            Embedding(EmbeddingPurpose.Search, Utc(12, 1, 9, 0), 0.2m),
            Embedding(EmbeddingPurpose.Vectorization, Utc(12, 2, 9, 0), 0.2999999m));
        _chat.Answer("Nu am găsit nimic.");

        var answer = await Answered();

        answer.Outcome.Should().Be(ChatOutcome.Answered);
        _chat.Calls.Should().HaveCount(1);
    }

    // 1 December, 00:30 in Bucharest, is still 30 November in UTC: a month cut in UTC would count the call of
    // 30 November, 23:59 in Bucharest, and miss the one of 1 December, 00:00.
    [Fact]
    public async Task Handle_CountsTheCalendarMonthOfTheSchedulesClock()
    {
        Clock.UtcNow.Returns(Utc(11, 30, 22, 30));
        await Written(Chat(Utc(11, 30, 21, 59), 5m));
        _chat.Answer("Nu.");

        (await Answered()).Outcome.Should().Be(ChatOutcome.Answered);

        await Written(Chat(Utc(11, 30, 22, 0), Limit));
        (await Ask()).Error.Should().Be(ChatErrors.MonthlyLimitReached);
        _chat.Calls.Should().HaveCount(1);
    }

    [Fact]
    public async Task Handle_CallsWrittenBeforeThePrices_AddNothing()
    {
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO chat_calls (id, model, input_tokens, output_tokens, called_at) VALUES ({Guid.CreateVersion7()}, 'claude-opus-5-5', 900000000, 900000, {Utc(12, 1, 9, 0)})");
        }

        _chat.Answer("Nu.");

        (await Answered()).Outcome.Should().Be(ChatOutcome.Answered);
    }

    [Fact]
    public async Task Handle_AQuestionStartedUnderTheLimit_RunsToItsEnd_AndTheNextIsRefused()
    {
        await Written(Chat(Utc(12, 1, 9, 0), Limit - 0.000001m));
        _chat.AskFor((SearchTasksTool.Name, Search)).Answer("Nu am găsit nimic.");

        var answer = await Answered();

        answer.Outcome.Should().Be(ChatOutcome.Answered);
        _chat.Calls.Should().HaveCount(2);
        (await SpentThisMonth()).Should().BeGreaterThan(Limit);

        (await Ask()).Error.Should().Be(ChatErrors.MonthlyLimitReached);
        _chat.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task Handle_InAConversation_OverTheLimit_IsRefused_AndTheConversationKeepsWhatItHad()
    {
        _chat.Answer("Nu.");
        var first = await Answered();
        await Written(Chat(Utc(12, 2, 9, 30), Limit));

        var result = await Ask(first.ConversationId);

        result.Error.Should().Be(ChatErrors.MonthlyLimitReached);
        (await Rows()).Should().Be((2, 0, 1, 1));
    }

    [Fact]
    public async Task Handle_OverTheLimit_TheVectorizationAndTheTrialSearch_GoOn()
    {
        await Written(Chat(Utc(12, 1, 9, 0), 5m));
        var project = await CreateProject(builder => builder.WithKey("SUP").WithName("Suport").OwnedBy(_owner!));
        (await Create(NewTask(project, "Raport lunar pentru client"))).IsSuccess.Should().BeTrue();

        await using (var scope = NewScope())
        {
            var embedded = await scope.ServiceProvider.GetRequiredService<ICommandHandler<EmbedTasksCommand, EmbeddedTasks>>()
                .Handle(new EmbedTasksCommand(64), CancellationToken.None);
            embedded.Value.Tasks.Should().Be(1);
        }

        await using (var scope = NewScope())
        {
            var found = await scope.ServiceProvider.GetRequiredService<ICommandHandler<SearchTasksCommand, FoundTasksDto>>()
                .Handle(new SearchTasksCommand("raport lunar"), CancellationToken.None);
            found.Value.Tasks.Should().ContainSingle();
        }

        (await Ask()).Error.Should().Be(ChatErrors.MonthlyLimitReached);
        (await Rows()).Embedding.Should().Be(2);
        (await SpentThisMonth()).Should().BeGreaterThan(5m);
    }

    [Fact]
    public async Task Handle_WhenRefused_LogsTheNumbers_NotTheQuestion()
    {
        await Written(Chat(Utc(12, 1, 9, 0), 1.25m));

        await Ask();

        Logs.Entries.Should().Contain(entry => entry.Message.StartsWith("The chat refused a question: this month's calls cost 1.25 dollars", StringComparison.Ordinal));
        Logs.Entries.Should().NotContain(entry => entry.Message.Contains("raport", StringComparison.OrdinalIgnoreCase));
    }
}
