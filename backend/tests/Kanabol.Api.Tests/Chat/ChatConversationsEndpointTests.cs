using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Kanabol.Api.Tests.Projects;
using Kanabol.Api.Tests.Support;
using Kanabol.Domain.Authorization;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Api.Tests.Chat;

/// <summary>
/// SPEC section 23.1 over HTTP: GET /api/chat/conversations lists the caller's own, the latest question first, in
/// pages; GET /api/chat/conversations/{id} gives one with its questions as their asker got them; DELETE takes it for
/// good, 204, and leaves the calls to the models. Someone else's is 404 on both, as one that doesn't exist. chat.use
/// for all three. Against the second API, which has the chat on with the tests' fake models.
/// </summary>
public sealed class ChatConversationsEndpointTests(ApiFixture api) : ProjectApiTest(api)
{
    private const string Conversations = "/api/chat/conversations";

    private HttpClient _chatting = null!;

    private FakeChatModel Model => Api.ChatModel;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        Api.EmbeddingModel = new FakeEmbeddingModel();
        Api.ChatModel = new FakeChatModel();
        _chatting = Api.Searching.CreateClient();
    }

    public override async Task DisposeAsync()
    {
        _chatting.Dispose();
        await base.DisposeAsync();
    }

    private async Task<HttpResponseMessage> On(HttpMethod method, string path, string token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _chatting.SendAsync(request);
    }

    /// <summary>A question asked through the chat, which saves it; the id of the conversation it went into.</summary>
    private async Task<Guid> Asked(string token, string question, Guid? conversationId = null)
    {
        var response = await On(HttpMethod.Post, "/api/chat/answers", token, new { question, conversationId });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        return json.RootElement.GetProperty("conversationId").GetGuid();
    }

    [Fact]
    public async Task TheCaller_ListsReadsAndDeletes_TheirConversation()
    {
        var token = await TokenWith(Permissions.ChatUse);
        Model.Answer("Primul răspuns.").Answer("Al doilea răspuns.");
        var id = await Asked(token, "Prima întrebare");
        await Asked(token, "A doua întrebare", id);

        var list = await On(HttpMethod.Get, Conversations, token);
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var json = await JsonFrom(list))
        {
            var page = json.RootElement;
            page.GetProperty("page").GetInt32().Should().Be(1);
            page.GetProperty("pageSize").GetInt32().Should().Be(20);
            page.GetProperty("totalCount").GetInt32().Should().Be(1);
            var item = page.GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
            item.GetProperty("id").GetGuid().Should().Be(id);
            item.GetProperty("title").GetString().Should().Be("Prima întrebare");
            item.GetProperty("questionCount").GetInt32().Should().Be(2);
        }

        var one = await On(HttpMethod.Get, $"{Conversations}/{id}", token);
        one.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var json = await JsonFrom(one))
        {
            var questions = json.RootElement.GetProperty("questions").EnumerateArray().ToList();
            questions.Select(question => question.GetProperty("question").GetString()).Should().Equal("Prima întrebare", "A doua întrebare");
            questions.Select(question => question.GetProperty("text").GetString()).Should().Equal("Primul răspuns.", "Al doilea răspuns.");
            questions[0].GetProperty("outcome").GetString().Should().Be("Answered");
            questions[0].GetProperty("sources").GetArrayLength().Should().Be(0);
            questions[0].GetProperty("tokens").GetProperty("input").GetInt32().Should().BePositive();
        }

        var deleted = await On(HttpMethod.Delete, $"{Conversations}/{id}", token);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var after = await On(HttpMethod.Get, $"{Conversations}/{id}", token);
        after.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeFrom(after)).Should().Be("Chat.ConversationNotFound");
        await using var db = Api.Postgres.CreateContext();
        (await db.ChatQuestions.CountAsync(question => question.ConversationId == id)).Should().Be(0);
        (await db.ChatCalls.CountAsync()).Should().BeGreaterThanOrEqualTo(2, "the calls of the two questions stay");
    }

    [Fact]
    public async Task SomeoneElsesConversation_Is404_ToReadAndToDelete_AndIsntListed()
    {
        var owner = await TokenWith(Permissions.ChatUse);
        var other = await TokenWith(Permissions.ChatUse);
        Model.Answer("Al proprietarului.");
        var id = await Asked(owner, "Întrebarea lui");

        var read = await On(HttpMethod.Get, $"{Conversations}/{id}", other);
        var deleted = await On(HttpMethod.Delete, $"{Conversations}/{id}", other);
        var list = await On(HttpMethod.Get, Conversations, other);

        read.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeFrom(read)).Should().Be("Chat.ConversationNotFound");
        deleted.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeFrom(deleted)).Should().Be("Chat.ConversationNotFound");
        using var json = await JsonFrom(list);
        json.RootElement.GetProperty("totalCount").GetInt32().Should().Be(0);
        (await On(HttpMethod.Get, $"{Conversations}/{id}", owner)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task WithoutChatUse_AllThree_Are403()
    {
        var token = await TokenWith([.. Permissions.All.Where(permission => permission != Permissions.ChatUse)]);
        var id = Guid.CreateVersion7();

        foreach (var (method, path) in new[] { (HttpMethod.Get, Conversations), (HttpMethod.Get, $"{Conversations}/{id}"), (HttpMethod.Delete, $"{Conversations}/{id}") })
        {
            var response = await On(method, path, token);

            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");
            (await CodeFrom(response)).Should().Be("Auth.PermissionRequired");
        }
    }

    [Fact]
    public async Task TheList_WithAPageOutOfRange_Is400()
    {
        var token = await TokenWith(Permissions.ChatUse);

        var response = await On(HttpMethod.Get, $"{Conversations}?pageSize=101", token);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("errors").TryGetProperty("pageSize", out _).Should().BeTrue();
    }
}
