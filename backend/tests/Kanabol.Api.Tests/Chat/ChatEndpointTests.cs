using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Kanabol.Api.Tests.Projects;
using Kanabol.Api.Tests.Support;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Search.Commands.EmbedTasks;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Chat;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanabol.Api.Tests.Chat;

/// <summary>
/// SPEC sections 20, 23.1 and 23.5: POST /api/chat/answers, for chat.use, answers one question with the text, how it
/// ended, the sources, the searches, the tokens and the conversation it was saved in. Someone else's conversation is
/// 404, 409 Chat.TurnedOff with the chat off, 409 Chat.MonthlyLimitReached once the month's calls reach the limit,
/// 503 Chat.ModelFailed when the model doesn't answer, 400 without a question, and no text of the question or of the
/// answer in the logs. Against the second API, which has the chat on with the tests' fake models.
/// </summary>
public sealed class ChatEndpointTests(ApiFixture api) : ProjectApiTest(api)
{
    private const string Answers = "/api/chat/answers";
    private const string Question = "Avem vreun task despre raportul lunar?";
    private const string Query = "raport lunar";

    private HttpClient _chatting = null!;

    private FakeChatModel Model => Api.ChatModel;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        Api.EmbeddingModel = new FakeEmbeddingModel().Give(Query, 1f, 0f);
        Api.ChatModel = new FakeChatModel();
        _chatting = Api.Searching.CreateClient();
    }

    public override async Task DisposeAsync()
    {
        _chatting.Dispose();
        await base.DisposeAsync();
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string token, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Answers) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    /// <summary>One task made through the API, then its vector, as the worker would make it.</summary>
    private async Task<string> ATask()
    {
        var (owner, token) = await SignedIn(Permissions.TasksCreate);
        var project = await CreateProject(builder => builder.WithKey("CHT").WithName("Chat").OwnedBy(owner));
        Api.EmbeddingModel.Give("Raport lunar pentru client", 1f, 0f);
        var created = await Send(HttpMethod.Post, $"{Projects}/{project.Id}/tasks", token, new { title = "Raport lunar pentru client", priority = "Medium" });
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        await using var scope = Api.Searching.Services.CreateAsyncScope();
        var embedded = await scope.ServiceProvider.GetRequiredService<ICommandHandler<EmbedTasksCommand, EmbeddedTasks>>()
            .Handle(new EmbedTasksCommand(64), CancellationToken.None);
        embedded.IsSuccess.Should().BeTrue();
        return $"{project.Key}-1";
    }

    [Fact]
    public async Task Ask_WithChatUse_AnswersTheText_TheSources_TheSearches_AndTheTokens()
    {
        var key = await ATask();
        var token = await TokenWith(Permissions.ChatUse);
        Model.AskFor((SearchTasksTool.Name, $$"""{"query":"{{Query}}"}""")).Answer($"Da, {key}.");

        var response = await Post(_chatting, token, new { question = Question });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        var answer = json.RootElement;
        answer.GetProperty("text").GetString().Should().Be($"Da, {key}.");
        answer.GetProperty("outcome").GetString().Should().Be("Answered");
        var source = answer.GetProperty("sources").EnumerateArray().Should().ContainSingle().Subject;
        source.GetProperty("key").GetString().Should().Be(key);
        source.GetProperty("title").GetString().Should().Be("Raport lunar pentru client");
        source.GetProperty("projectName").GetString().Should().Be("Chat");
        var search = answer.GetProperty("searches").EnumerateArray().Should().ContainSingle().Subject;
        search.GetProperty("query").GetString().Should().Be(Query);
        search.GetProperty("date").GetString().Should().Be("Created");
        search.GetProperty("includeArchived").GetBoolean().Should().BeFalse();
        search.GetProperty("found").GetInt32().Should().Be(1);
        var tokens = answer.GetProperty("tokens");
        tokens.GetProperty("search").GetInt32().Should().Be(FakeEmbeddingModel.TokensOf(Query));
        tokens.GetProperty("input").GetInt32().Should().BePositive();
        tokens.GetProperty("output").GetInt32().Should().BePositive();
    }

    // SPEC section 21.3: chat.use alone is enough for the figures, with no other permission and no project.
    [Fact]
    public async Task Ask_WithOnlyChatUse_GetsTheFiguresOfAReport_AndTheCountOfTheTasks()
    {
        await ATask();
        var token = await TokenWith(Permissions.ChatUse);
        Model.AskFor((ReportTool.Name, """{"report":"completed","from":"2026-10-05","to":"2026-11-01","by":"month"}"""), (CountTasksTool.Name, "{}"))
            .Answer("Un task deschis, niciunul terminat.");

        var response = await Post(_chatting, token, new { question = "Câte task-uri sunt deschise și câte s-au terminat?" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("text").GetString().Should().Be("Un task deschis, niciunul terminat.");
        var results = Model.Calls[1].Messages[2].Should().BeOfType<ChatMessage.ToolResults>().Subject.Results;
        results.Should().HaveCount(2).And.OnlyContain(result => !result.Failed);
        results[0].Content.Should().Contain("\"total\":0");
        results[1].Content.Should().Contain("\"open\":1").And.Contain("Chat (CHT)");
        var figures = json.RootElement.GetProperty("figures").EnumerateArray().ToList();
        figures.Should().HaveCount(2);
        figures[0].GetProperty("kind").GetString().Should().Be("completed");
        figures[0].GetProperty("from").GetString().Should().Be("2026-10-05");
        figures[0].GetProperty("to").GetString().Should().Be("2026-11-01");
        figures[0].GetProperty("by").GetString().Should().Be("Month");
        figures[0].GetProperty("project").ValueKind.Should().Be(JsonValueKind.Null);
        figures[1].GetProperty("kind").GetString().Should().Be("tasks_now");
        figures[1].GetProperty("from").ValueKind.Should().Be(JsonValueKind.Null);
        json.RootElement.GetProperty("searches").GetArrayLength().Should().Be(0);
    }

    // SPEC sections 27.1 and 27.5: chat.use alone is enough for a task's duration, which is a figure with the key
    // asked about and how many similar tasks it is of, saved with the question as the asker got it.
    [Fact]
    public async Task Ask_WithOnlyChatUse_GetsATasksDuration_AsAFigure_SavedWithTheQuestion()
    {
        var key = await ATask();
        var token = await TokenWith(Permissions.ChatUse);
        Model.AskFor((EstimateTaskTool.Name, $$"""{"key":"{{key}}"}""")).Answer($"Pentru {key} istoricul e prea mic.");

        var response = await Post(_chatting, token, new { question = $"Cât ar dura {key}?" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        var results = Model.Calls[1].Messages[2].Should().BeOfType<ChatMessage.ToolResults>().Subject.Results;
        results.Single().Content.Should().Contain("\"history_too_small\":true").And.Contain("Raport lunar pentru client");
        var figure = json.RootElement.GetProperty("figures").EnumerateArray().Should().ContainSingle().Subject;
        figure.GetProperty("kind").GetString().Should().Be("duration");
        figure.GetProperty("task").GetString().Should().Be(key);
        figure.GetProperty("text").ValueKind.Should().Be(JsonValueKind.Null);
        figure.GetProperty("similar").GetInt32().Should().Be(0);
        figure.GetProperty("from").ValueKind.Should().Be(JsonValueKind.Null);
        json.RootElement.GetProperty("sources").EnumerateArray().Single().GetProperty("key").GetString().Should().Be(key);
        json.RootElement.GetProperty("searches").GetArrayLength().Should().Be(0);
        json.RootElement.GetProperty("tokens").GetProperty("search").GetInt32().Should().BePositive();

        var conversation = await Send(HttpMethod.Get, $"/api/chat/conversations/{json.RootElement.GetProperty("conversationId").GetGuid()}", token);
        using var saved = await JsonFrom(conversation);
        var savedFigure = saved.RootElement.GetProperty("questions")[0].GetProperty("figures")[0];
        savedFigure.GetProperty("kind").GetString().Should().Be("duration");
        savedFigure.GetProperty("task").GetString().Should().Be(key);
        savedFigure.GetProperty("similar").GetInt32().Should().Be(0);
    }

    // SPEC section 23.1: the answered question is saved, and the answer says in which conversation.
    [Fact]
    public async Task Ask_SavesTheQuestion_AndTellsItsConversation_WhichTheNextQuestionCanName()
    {
        var token = await TokenWith(Permissions.ChatUse);
        Model.Answer("Primul.").Answer("Al doilea.");

        var first = await Post(_chatting, token, new { question = "Prima întrebare" });
        using var firstJson = await JsonFrom(first);
        var conversationId = firstJson.RootElement.GetProperty("conversationId").GetGuid();
        var second = await Post(_chatting, token, new { question = "A doua întrebare", conversationId });

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        using var secondJson = await JsonFrom(second);
        secondJson.RootElement.GetProperty("conversationId").GetGuid().Should().Be(conversationId);
        await using var db = Api.Postgres.CreateContext();
        (await db.ChatQuestions.CountAsync(question => question.ConversationId == conversationId)).Should().Be(2);
    }

    [Fact]
    public async Task Ask_WithSomeoneElsesConversation_Returns404_AndAsksNoModel()
    {
        var owner = await TokenWith(Permissions.ChatUse);
        var other = await TokenWith(Permissions.ChatUse);
        Model.Answer("Al proprietarului.");
        using var theirs = await JsonFrom(await Post(_chatting, owner, new { question = "Întrebarea lui" }));
        var conversationId = theirs.RootElement.GetProperty("conversationId").GetGuid();

        var response = await Post(_chatting, other, new { question = "Ce a întrebat?", conversationId });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeFrom(response)).Should().Be("Chat.ConversationNotFound");
        Model.Calls.Should().ContainSingle("only the owner's question reached the model");
    }

    [Fact]
    public async Task Ask_WithoutChatUse_Returns403_AndAsksNoModel()
    {
        var token = await TokenWith([.. Permissions.All.Where(permission => permission != Permissions.ChatUse)]);

        var response = await Post(_chatting, token, new { question = Question });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeFrom(response)).Should().Be("Auth.PermissionRequired");
        Model.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Ask_WithoutAToken_Returns401()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Answers) { Content = JsonContent.Create(new { question = Question }) };

        var response = await _chatting.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Ask_OnTheApiWithTheChatOff_Returns409ChatTurnedOff()
    {
        var token = await TokenWith(Permissions.ChatUse);

        var response = await Post(Client, token, new { question = Question });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodeFrom(response)).Should().Be("Chat.TurnedOff");
    }

    // On the API's own clock, so the call is in its current month; the limit is the one the tests turn the chat on with.
    [Fact]
    public async Task Ask_WhenThisMonthsCallsReachTheLimit_Returns409ChatMonthlyLimitReached_AndAsksNoModel()
    {
        var token = await TokenWith(Permissions.ChatUse);
        await using (var db = Api.Postgres.CreateContext())
        {
            db.ChatCalls.Add(new ChatCall("claude-opus-5-5", 3400, 100, 0, 0, FakeChatModel.MonthlyLimitUsd, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        Model.Answer("Nu.");

        var response = await Post(_chatting, token, new { question = Question });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodeFrom(response)).Should().Be("Chat.MonthlyLimitReached");
        Model.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Ask_WhenTheModelDoesntAnswer_Returns503ChatModelFailed()
    {
        var token = await TokenWith(Permissions.ChatUse);
        Model.Fail();

        var response = await Post(_chatting, token, new { question = Question });

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await CodeFrom(response)).Should().Be("Chat.ModelFailed");
    }

    [Fact]
    public async Task Ask_WithoutAQuestion_Returns400OnQuestion_AndAsksNoModel()
    {
        var token = await TokenWith(Permissions.ChatUse);

        var response = await Post(_chatting, token, new { includeArchived = true });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("errors").TryGetProperty("question", out _).Should().BeTrue();
        Model.Calls.Should().BeEmpty();
    }

    // SPEC section 25.4: the answer says the model, and a model is chosen only with chat.choose_model, from the token.
    [Fact]
    public async Task Ask_WithAModel_AndChatChooseModel_AnswersOnIt_AndSaysSo()
    {
        var token = await TokenWith(Permissions.ChatUse, Permissions.ChatChooseModel);
        Model.Answer("Nimic.");

        var response = await Post(_chatting, token, new { question = Question, model = FakeChatModel.DefaultId });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        var model = json.RootElement.GetProperty("model");
        (model.GetProperty("id").GetString(), model.GetProperty("name").GetString()).Should().Be((FakeChatModel.DefaultId, FakeChatModel.DefaultName));
        Model.Calls.Should().ContainSingle().Which.Model.Should().Be(FakeChatModel.DefaultId);
    }

    [Fact]
    public async Task Ask_WithAModel_WithoutChatChooseModel_Returns403_AndAsksNoModel()
    {
        var token = await TokenWith(Permissions.ChatUse);

        var response = await Post(_chatting, token, new { question = Question, model = FakeChatModel.DefaultId });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeFrom(response)).Should().Be("Auth.PermissionRequired");
        Model.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Ask_WithAModelNotInTheList_Returns400OnModel_AndAsksNoModel()
    {
        var token = await TokenWith(Permissions.ChatUse, Permissions.ChatChooseModel);

        var response = await Post(_chatting, token, new { question = Question, model = "claude-opus-5-5" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("errors").EnumerateObject().Select(error => error.Name).Should().Equal("model");
        Model.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Ask_WithAModelAndAConversation_Returns400OnModel()
    {
        var token = await TokenWith(Permissions.ChatUse, Permissions.ChatChooseModel);

        var response = await Post(_chatting, token, new { question = Question, conversationId = Guid.CreateVersion7(), model = FakeChatModel.DefaultId });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("errors").EnumerateObject().Select(error => error.Name).Should().Equal("model");
    }

    // SPEC section 20.7: the logs hold numbers, never the question, the search's text or the answer.
    [Fact]
    public async Task Ask_KeepsTheQuestionAndTheAnswerOutOfTheApisLogs()
    {
        var key = await ATask();
        var token = await TokenWith(Permissions.ChatUse);
        const string Written = "Răspunsul scris de model";
        Model.AskFor((SearchTasksTool.Name, $$"""{"query":"{{Query}}"}""")).Answer($"{Written}: {key}.");

        (await Post(_chatting, token, new { question = Question })).StatusCode.Should().Be(HttpStatusCode.OK);

        var logs = Api.Searching.Logs.Events;
        logs.Should().Contain(entry => entry.RenderMessage(null).StartsWith($"The chat ended as Answered on \"{FakeChatModel.DefaultId}\" after 1 tool rounds, 1 searches and 0 calls for figures", StringComparison.Ordinal));
        foreach (var text in new[] { Question, Query, Written })
        {
            logs.Should().NotContain(entry =>
                entry.RenderMessage(null).Contains(text, StringComparison.OrdinalIgnoreCase)
                || entry.Properties.Values.Any(value => value.ToString().Contains(text, StringComparison.OrdinalIgnoreCase)));
        }
    }
}
