using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Kanabol.Api.Tests.Support;
using Kanabol.Domain.Authorization;
using Kanabol.Tests.Shared.Fakes;

namespace Kanabol.Api.Tests.Settings;

/// <summary>
/// GET and PUT /api/settings/chat-model (SPEC section 25.2, group 33), for settings.manage alone: the models of
/// Chat:Models with their list prices and the default one; a change answers the same, a model outside the list is 400
/// on defaultModel and the chat off 409 Chat.TurnedOff. Against both APIs: the first has the chat off, the second has
/// it on, with the tests' one fake model.
/// </summary>
public sealed class ChatModelSettingsEndpointTests(ApiFixture api) : ManagementApiTest(api)
{
    private const string ChatModel = "/api/settings/chat-model";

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

    private static async Task<HttpResponseMessage> SendTo(HttpClient client, HttpMethod method, string token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, ChatModel);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Get_WithSettingsManage_GivesTheModelsWithTheirListPrices_AndTheDefault()
    {
        var token = await TokenWith(Permissions.SettingsManage);

        var response = await SendTo(_chatting, HttpMethod.Get, token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("enabled").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("defaultModel").GetString().Should().Be(FakeChatModel.DefaultId);
        var model = json.RootElement.GetProperty("models").EnumerateArray().Should().ContainSingle().Subject;
        model.EnumerateObject().Select(property => property.Name)
            .Should().Equal("id", "name", "inputUsdPerMillionTokens", "outputUsdPerMillionTokens");
        (model.GetProperty("id").GetString(), model.GetProperty("name").GetString()).Should().Be((FakeChatModel.DefaultId, FakeChatModel.DefaultName));
        (model.GetProperty("inputUsdPerMillionTokens").GetDecimal(), model.GetProperty("outputUsdPerMillionTokens").GetDecimal())
            .Should().Be((FakeChatModel.InputUsdPerMillionTokens, FakeChatModel.OutputUsdPerMillionTokens));
    }

    [Fact]
    public async Task Get_WithTheChatOff_IsOff_WithNoModel()
    {
        var token = await TokenWith(Permissions.SettingsManage);

        var response = await SendTo(Client, HttpMethod.Get, token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("enabled").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("models").GetArrayLength().Should().Be(0);
        json.RootElement.GetProperty("defaultModel").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
    }

    // The list prices are what the model costs, not what the chat spent, and only for settings.manage (SPEC section 25.2).
    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    public async Task WithoutSettingsManage_Returns403_EvenWithEveryChatPermission(string method)
    {
        var token = await TokenWith(Permissions.ChatUse, Permissions.ChatCosts, Permissions.ChatChooseModel);

        var response = await SendTo(_chatting, new HttpMethod(method), token, method == "PUT" ? new { defaultModel = FakeChatModel.DefaultId } : null);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeFrom(response)).Should().Be("Auth.PermissionRequired");
    }

    [Fact]
    public async Task Put_WithSettingsManage_Returns200WithTheSettings()
    {
        var token = await TokenWith(Permissions.SettingsManage);

        var response = await SendTo(_chatting, HttpMethod.Put, token, new { defaultModel = FakeChatModel.DefaultId });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("defaultModel").GetString().Should().Be(FakeChatModel.DefaultId);
    }

    [Theory]
    [InlineData("claude-opus-5-5")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Put_AModelNotInTheList_Returns400OnDefaultModel(string? model)
    {
        var token = await TokenWith(Permissions.SettingsManage);

        var response = await SendTo(_chatting, HttpMethod.Put, token, new { defaultModel = model });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("errors").EnumerateObject().Select(error => error.Name).Should().Equal("defaultModel");
    }

    [Fact]
    public async Task Put_WithTheChatOff_Returns409TurnedOff()
    {
        var token = await TokenWith(Permissions.SettingsManage);

        var response = await SendTo(Client, HttpMethod.Put, token, new { defaultModel = FakeChatModel.DefaultId });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodeFrom(response)).Should().Be("Chat.TurnedOff");
    }
}
