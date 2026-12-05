using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Auth;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Tests.Features.Tasks;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Chat;
using Kanabol.Domain.Users;
using Kanabol.Tests.Shared.Database;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC sections 25.2 to 25.4, in the tool loop: a new conversation goes to the model chosen with chat.choose_model, or
/// to the default one, the Admin's choice or else the first of Chat:Models; a started conversation keeps its model,
/// and one without a model, or whose model left the list, takes the default and keeps it. The model is checked after
/// the chat off and before the limit, the conversation and any call, and a refusal saves nothing. On a real
/// PostgreSQL, against the fake models.
/// </summary>
public sealed class AskChatModelTests(PostgresFixture postgres) : TaskHandlerTest(postgres)
{
    private const string Haiku = "claude-haiku-5-5";
    private const string Sonnet = "claude-sonnet-5-5";
    private const string Opus = "claude-opus-5-5";

    private static readonly DateTimeOffset _now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeChatModel _chat = new();
    private User _asker = null!;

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
            var haiku = FakeChatModel.Model(Haiku, "Haiku 5.5", "low");
            (haiku.InputUsdPerMillionTokens, haiku.OutputUsdPerMillionTokens) = (0.1m, 0.5m);
            options.Models = [haiku, FakeChatModel.Model(Sonnet, "Sonnet 5.5", "high")];
            options.MonthlyLimitUsd = FakeChatModel.MonthlyLimitUsd;
            options.MaxToolRounds = 1;
        });
        services.AddSingleton<IEmbeddingModel>(new FakeEmbeddingModel());
        services.AddSingleton<IChatModel>(_chat);
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        Clock.UtcNow.Returns(_now);
        _asker = await CreateUser("asker@example.com");
        SignIn(_asker);
        HoldsInToken(Permissions.ChatUse, Permissions.ChatChooseModel);
    }

    private async Task<Result<ChatAnswerDto>> Ask(string? model = null, Guid? conversationId = null)
    {
        await using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<AskChatCommand, ChatAnswerDto>>()
            .Handle(new AskChatCommand("Câte task-uri sunt?", ConversationId: conversationId, Model: model), CancellationToken.None);
    }

    private async Task<ChatAnswerDto> Answer(string? model = null, Guid? conversationId = null)
    {
        _chat.Answer("Sunt 3.");
        var result = await Ask(model, conversationId);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.ToString() : "");
        return result.Value;
    }

    private async Task DefaultIs(string model)
    {
        await using var db = Postgres.CreateContext();
        await db.Database.ExecuteSqlAsync($"DELETE FROM chat_settings");
        await db.Database.ExecuteSqlAsync($"INSERT INTO chat_settings (id, default_model) VALUES ({ChatSettings.TheId}, {model})");
    }

    private async Task<ChatConversation> Conversation(Guid id)
    {
        await using var db = Postgres.CreateContext();
        return await db.ChatConversations.AsNoTracking().Include(conversation => conversation.Questions).SingleAsync(conversation => conversation.Id == id);
    }

    private async Task<int> SavedQuestions()
    {
        await using var db = Postgres.CreateContext();
        return await db.ChatQuestions.CountAsync();
    }

    private async Task Run(string sql)
    {
        await using var db = Postgres.CreateContext();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    [Fact]
    public async Task Handle_ANewConversationWithoutAModel_GoesToTheFirstOfTheList_AndKeepsIt()
    {
        var answer = await Answer();

        _chat.Calls.Should().ContainSingle().Which.Should().Match<ChatRequest>(request => request.Model == Haiku && request.Effort == "low");
        answer.Model.Should().Be(new ChatModelDto(Haiku, "Haiku 5.5"));
        var stored = await Conversation(answer.ConversationId);
        stored.Model.Should().Be(Haiku);
        stored.Questions.Should().ContainSingle().Which.Model.Should().Be(Haiku);
    }

    [Fact]
    public async Task Handle_ANewConversationWithoutAModel_GoesToTheOneTheAdminChose()
    {
        await DefaultIs(Sonnet);

        var answer = await Answer();

        _chat.Calls.Single().Should().Match<ChatRequest>(request => request.Model == Sonnet && request.Effort == "high");
        answer.Model.Should().Be(new ChatModelDto(Sonnet, "Sonnet 5.5"));
    }

    // The row isn't rewritten when its model leaves the list: the first is the default meanwhile (SPEC section 25.2).
    [Fact]
    public async Task Handle_WhenTheModelTheAdminChoseLeftTheList_GoesToTheFirst()
    {
        await DefaultIs(Opus);

        (await Answer()).Model.Id.Should().Be(Haiku);
    }

    [Fact]
    public async Task Handle_AModelChosenWithChatChooseModel_GoesToIt_AtItsPrices()
    {
        var answer = await Answer(Haiku);

        answer.Model.Id.Should().Be(Haiku);
        await using var db = Postgres.CreateContext();
        var call = await db.ChatCalls.SingleAsync();
        call.Model.Should().Be(Haiku);
        call.CostUsd.Should().Be(((call.InputTokens * 0.1m) + (call.OutputTokens * 0.5m)) / 1_000_000m);
    }

    [Fact]
    public async Task Handle_AModelChosenWithoutChatChooseModel_IsRefused_BeforeAnyCall()
    {
        HoldsInToken(Permissions.ChatUse);
        _chat.Answer("Sunt 3.");

        var result = await Ask(Sonnet);

        result.Error.Should().Be(AuthErrors.PermissionRequired);
        _chat.Calls.Should().BeEmpty();
        (await SavedQuestions()).Should().Be(0);
        Logs.Entries.Should().Contain(entry => entry.Level == LogLevel.Warning
            && entry.Message == $"User {_asker.Id} chose a chat model without chat.choose_model");
    }

    // Without the permission, the default model answers: nobody is refused for not choosing (SPEC section 25.7).
    [Fact]
    public async Task Handle_WithoutChatChooseModel_AndNoModel_GoesToTheDefault()
    {
        HoldsInToken(Permissions.ChatUse);

        (await Answer()).Model.Id.Should().Be(Haiku);
    }

    [Theory]
    [InlineData(Opus)]
    [InlineData("claude-haiku-5-5 ")]
    [InlineData("CLAUDE-HAIKU-5-5")]
    [InlineData("")]
    public async Task Handle_AModelNotInTheList_IsA400OnModel_BeforeAnyCall(string model)
    {
        _chat.Answer("Sunt 3.");

        var result = await Ask(model);

        result.Error.Should().BeOfType<ValidationError>().Which.Errors.Keys.Should().Equal(nameof(AskChatCommand.Model));
        _chat.Calls.Should().BeEmpty();
        (await SavedQuestions()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_AModelWithAConversation_IsA400OnModel_TheConversationKeepsItsOwn()
    {
        var started = await Answer(Sonnet);

        var result = await Ask(Haiku, started.ConversationId);

        result.Error.Should().BeOfType<ValidationError>().Which.Errors.Keys.Should().Equal(nameof(AskChatCommand.Model));
        _chat.Calls.Should().ContainSingle();
    }

    // The list is checked only with the chat on, so with it off there is no model to refuse (SPEC section 25.4).
    [Fact]
    public async Task Handle_WithTheChatOff_IsTurnedOff_WhateverTheModel()
    {
        await using var scope = NewScope();
        scope.ServiceProvider.GetRequiredService<IOptions<ChatOptions>>().Value.Enabled = false;
        try
        {
            (await Ask(Opus)).Error.Should().Be(ChatErrors.TurnedOff);
        }
        finally
        {
            scope.ServiceProvider.GetRequiredService<IOptions<ChatOptions>>().Value.Enabled = true;
        }
    }

    // The model comes before the limit: an unknown one is a 400 even in a month that reached it (SPEC section 25.4).
    [Fact]
    public async Task Handle_AModelNotInTheList_InAMonthOverTheLimit_IsA400OnModel()
    {
        await using (var db = Postgres.CreateContext())
        {
            db.ChatCalls.Add(new ChatCall(Haiku, 1, 1, 0, 0, FakeChatModel.MonthlyLimitUsd, _now));
            await db.SaveChangesAsync();
        }

        (await Ask(Opus)).Error.Should().BeOfType<ValidationError>();
        (await Ask(Haiku)).Error.Should().Be(ChatErrors.MonthlyLimitReached);
    }

    [Fact]
    public async Task Handle_AStartedConversation_KeepsItsModel_AfterTheDefaultChanged()
    {
        var started = await Answer(Sonnet);
        await DefaultIs(Haiku);

        var next = await Answer(conversationId: started.ConversationId);

        next.Model.Id.Should().Be(Sonnet);
        _chat.Calls.Select(request => request.Model).Should().Equal(Sonnet, Sonnet);
        (await Conversation(started.ConversationId)).Questions.Select(question => question.Model).Should().Equal(Sonnet, Sonnet);
    }

    // From groups 28 and 29: the conversation takes the default and keeps it, its earlier questions keep none.
    [Fact]
    public async Task Handle_AConversationWithoutAModel_TakesTheDefault_AndKeepsIt()
    {
        var old = await Answer();
        await Run("UPDATE chat_conversations SET model = NULL; UPDATE chat_questions SET model = NULL");
        await DefaultIs(Sonnet);

        var next = await Answer(conversationId: old.ConversationId);

        next.Model.Id.Should().Be(Sonnet);
        var stored = await Conversation(old.ConversationId);
        stored.Model.Should().Be(Sonnet);
        stored.Questions.OrderBy(question => question.AskedAt).ThenBy(question => question.Id).Select(question => question.Model)
            .Should().Equal(null, Sonnet);
    }

    [Fact]
    public async Task Handle_AConversationWhoseModelLeftTheList_TakesTheDefault()
    {
        var old = await Answer();
        await Run($"UPDATE chat_conversations SET model = '{Opus}'; UPDATE chat_questions SET model = '{Opus}'");

        var next = await Answer(conversationId: old.ConversationId);

        next.Model.Id.Should().Be(Haiku);
        (await Conversation(old.ConversationId)).Model.Should().Be(Haiku);
    }

    // A failure saves nothing (SPEC section 23.1), not even the conversation's new model; the call's row stays.
    [Fact]
    public async Task Handle_WhenTheModelFails_TheConversationKeepsTheModelItHad()
    {
        var old = await Answer();
        await Run($"UPDATE chat_conversations SET model = '{Opus}'");
        _chat.AskFor((GetTaskTool.Name, """{"key":"SUP-1"}""")).Fail(afterCalls: 1);

        (await Ask(conversationId: old.ConversationId)).Error.Should().Be(ChatErrors.ModelFailed);

        (await Conversation(old.ConversationId)).Model.Should().Be(Opus);
        await using var db = Postgres.CreateContext();
        (await db.ChatCalls.CountAsync()).Should().Be(2);
    }
}
