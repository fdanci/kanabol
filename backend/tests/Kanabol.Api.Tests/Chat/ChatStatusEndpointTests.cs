using System.Net;
using System.Net.Http.Headers;
using Kanabol.Api.Tests.Support;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Chat;
using Kanabol.Tests.Shared.Fakes;

namespace Kanabol.Api.Tests.Chat;

/// <summary>
/// SPEC sections 24.2 and 25.5 over HTTP: GET /api/chat/status, for chat.use, says whether the chat is on and whether
/// this month's calls reached the monthly limit, and gives the models by id and name with the default one, with nothing
/// else: no amount, no limit and no price. Against both APIs: the first
/// has the chat off, the second has it on, with the limit the tests turn the chat on with. It asks no model.
/// </summary>
public sealed class ChatStatusEndpointTests(ApiFixture api) : ManagementApiTest(api)
{
    private const string Status = "/api/chat/status";

    private HttpClient _chatting = null!;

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

    private static async Task<HttpResponseMessage> Get(HttpClient client, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Status);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request);
    }

    /// <summary>The two answers, and that there is nothing else in the body: no sum of the month and no limit.</summary>
    private static async Task<(bool Enabled, bool MonthlyLimitReached)> Read(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        var status = json.RootElement;
        status.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo("enabled", "monthlyLimitReached", "models", "defaultModel", "filesInSearch");
        return (status.GetProperty("enabled").GetBoolean(), status.GetProperty("monthlyLimitReached").GetBoolean());
    }

    [Fact]
    public async Task Status_OnTheApiWithTheChatOff_IsOff()
    {
        var token = await TokenWith(Permissions.ChatUse);

        var status = await Read(await Get(Client, token));

        status.Should().Be((false, false));
    }

    [Fact]
    public async Task Status_WithTheChatOn_UnderTheLimit_IsOn()
    {
        var token = await TokenWith(Permissions.ChatUse);

        var status = await Read(await Get(_chatting, token));

        status.Should().Be((true, false));
        Api.ChatModel.Calls.Should().BeEmpty();
    }

    // On the API's own clock, so the call is in its current month.
    [Fact]
    public async Task Status_WhenThisMonthsCallsReachTheLimit_IsReached_WithoutAnyAmount()
    {
        var token = await TokenWith(Permissions.ChatUse);
        await using (var db = Api.Postgres.CreateContext())
        {
            db.ChatCalls.Add(new ChatCall("claude-opus-5-5", 3400, 100, 0, 0, FakeChatModel.MonthlyLimitUsd, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        var status = await Read(await Get(_chatting, token));

        status.Should().Be((true, true));
        Api.ChatModel.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Status_WithoutChatUse_Returns403_EvenWithChatCosts()
    {
        var token = await TokenWith([.. Permissions.All.Where(permission => permission != Permissions.ChatUse)]);

        var response = await Get(_chatting, token);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeFrom(response)).Should().Be("Auth.PermissionRequired");
    }

    [Fact]
    public async Task Status_WithoutAToken_Returns401()
    {
        var response = await Get(_chatting, null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // A model's name isn't money, so anyone with chat.use has the list, without its prices (SPEC section 25.5).
    [Fact]
    public async Task Status_WithTheChatOn_GivesTheModelsByIdAndName_AndTheDefault()
    {
        var token = await TokenWith(Permissions.ChatUse);

        var response = await Get(_chatting, token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        var model = json.RootElement.GetProperty("models").EnumerateArray().Should().ContainSingle().Subject;
        model.EnumerateObject().Select(property => property.Name).Should().Equal("id", "name");
        (model.GetProperty("id").GetString(), model.GetProperty("name").GetString()).Should().Be((FakeChatModel.DefaultId, FakeChatModel.DefaultName));
        json.RootElement.GetProperty("defaultModel").GetString().Should().Be(FakeChatModel.DefaultId);
    }

    [Fact]
    public async Task Status_WithTheChatOff_HasNoModelAndNoDefault()
    {
        var token = await TokenWith(Permissions.ChatUse);

        using var json = await JsonFrom(await Get(Client, token));

        json.RootElement.GetProperty("models").GetArrayLength().Should().Be(0);
        json.RootElement.GetProperty("defaultModel").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
    }
}
