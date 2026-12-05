using System.Net;
using System.Text.Json;
using Kanabol.Api.Tests.Support;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Chat;
using Kanabol.Domain.Search;

namespace Kanabol.Api.Tests.Chat;

/// <summary>
/// SPEC section 23.4 over HTTP: GET /api/chat/costs, for chat.costs and not chat.use, with from, to and by read from
/// the address, and the answer's shape. Against the first API, which has the chat off: the calculator asks no model,
/// and the current month has no limit to be held against. The rules of the sums are in the handler's tests.
/// </summary>
public sealed class ChatCostsEndpointTests(ApiFixture api) : ManagementApiTest(api)
{
    private const string Costs = "/api/chat/costs";

    private async Task Written(params object[] calls)
    {
        await using var db = Api.Postgres.CreateContext();
        db.AddRange(calls);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task WithChatCosts_AndTheChatOff_GivesTheMonths_WithCallsTokensAndDollars()
    {
        var at = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        await Written(
            new ChatCall("claude-opus-5-5", 46, 120, 3355, 3310, 0.020021m, at),
            new EmbeddingCall(EmbeddingPurpose.Search, "text-embedding-3-small", 1, 12, 0.0000003m, at));
        var token = await TokenWith(Permissions.ChatCosts);

        var response = await Send(HttpMethod.Get, $"{Costs}?from=2026-11-01&to=2026-12-31", token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        var costs = json.RootElement;
        costs.GetProperty("from").GetString().Should().Be("2026-11-01");
        costs.GetProperty("to").GetString().Should().Be("2026-12-31");
        costs.GetProperty("by").GetString().Should().Be("Month");
        costs.GetProperty("timeZone").GetString().Should().NotBeNullOrEmpty();
        var total = costs.GetProperty("total");
        total.GetProperty("chat").GetProperty("calls").GetInt32().Should().Be(1);
        total.GetProperty("chat").GetProperty("inputTokens").GetInt64().Should().Be(46);
        total.GetProperty("chat").GetProperty("outputTokens").GetInt64().Should().Be(120);
        total.GetProperty("chat").GetProperty("cacheWriteTokens").GetInt64().Should().Be(3355);
        total.GetProperty("chat").GetProperty("cacheReadTokens").GetInt64().Should().Be(3310);
        total.GetProperty("chat").GetProperty("costUsd").GetDecimal().Should().Be(0.020021m);
        total.GetProperty("search").GetProperty("tokens").GetInt64().Should().Be(12);
        total.GetProperty("search").GetProperty("costUsd").GetDecimal().Should().Be(0.0000003m);
        total.GetProperty("vectorization").GetProperty("calls").GetInt32().Should().Be(0);
        total.GetProperty("costUsd").GetDecimal().Should().Be(0.0200213m);
        total.GetProperty("callsWithoutCost").GetInt32().Should().Be(0);
        costs.GetProperty("periods").EnumerateArray().Select(period => (period.GetProperty("from").GetString(), period.GetProperty("to").GetString()))
            .Should().Equal(("2026-11-01", "2026-11-30"), ("2026-12-01", "2026-12-31"));
        var month = costs.GetProperty("currentMonth");
        month.GetProperty("from").GetString().Should().EndWith("-01");
        month.GetProperty("to").GetString().Should().NotBeNullOrEmpty();
        month.GetProperty("costUsd").GetDecimal().Should().BeGreaterThanOrEqualTo(0m);
        month.GetProperty("limitUsd").ValueKind.Should().Be(JsonValueKind.Null);
        month.GetProperty("reached").GetBoolean().Should().BeFalse();
        // With the chat off there's no list of models: the call's model is a row of its own, without a name.
        var model = costs.GetProperty("models").EnumerateArray().Should().ContainSingle().Subject;
        model.GetProperty("id").GetString().Should().Be("claude-opus-5-5");
        model.GetProperty("name").ValueKind.Should().Be(JsonValueKind.Null);
        model.GetProperty("calls").GetInt32().Should().Be(1);
        model.GetProperty("inputTokens").GetInt64().Should().Be(46);
        model.GetProperty("outputTokens").GetInt64().Should().Be(120);
        model.GetProperty("cacheWriteTokens").GetInt64().Should().Be(3355);
        model.GetProperty("cacheReadTokens").GetInt64().Should().Be(3310);
        model.GetProperty("costUsd").GetDecimal().Should().Be(0.020021m);
        model.GetProperty("callsWithoutCost").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task ByDay_IsReadFromTheAddress()
    {
        var token = await TokenWith(Permissions.ChatCosts);

        var response = await Send(HttpMethod.Get, $"{Costs}?from=2026-12-01&to=2026-12-03&by=day", token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = await JsonFrom(response);
        json.RootElement.GetProperty("by").GetString().Should().Be("Day");
        json.RootElement.GetProperty("periods").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task WithoutChatCosts_Is403_EvenWithEveryOtherPermission()
    {
        var token = await TokenWith([.. Permissions.All.Where(permission => permission != Permissions.ChatCosts)]);

        var response = await Send(HttpMethod.Get, Costs, token);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("?from=2026-12-01")]
    [InlineData("?from=2026-12-02&to=2026-12-01")]
    [InlineData("?from=2026-01-01&to=2027-01-02")]
    public async Task APeriodThatIsntOne_Is400(string query)
    {
        var token = await TokenWith(Permissions.ChatCosts);

        var response = await Send(HttpMethod.Get, Costs + query, token);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CodeFrom(response)).Should().Be("Validation");
    }

    [Theory]
    [InlineData("?from=ieri&to=azi")]
    [InlineData("?by=week")]
    public async Task WhatIsntADayOrAStep_Is400(string query)
    {
        var token = await TokenWith(Permissions.ChatCosts);

        var response = await Send(HttpMethod.Get, Costs + query, token);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
