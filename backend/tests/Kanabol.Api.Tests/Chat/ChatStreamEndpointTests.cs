using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kanabol.Api.Tests.Projects;
using Kanabol.Api.Tests.Support;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Chat;
using Kanabol.Tests.Shared.Fakes;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Api.Tests.Chat;

/// <summary>
/// SPEC section 28.6: POST /api/chat/answers with Accept: text/event-stream gives the answer as it flows, as
/// server-sent events: started with the answer's id, each piece of text, then the whole answer or the error. A
/// question refused before the answer keeps its status. POST /api/chat/answers/{id}/stop stops one of the asker's own,
/// saved with what came (section 28.3), and the asker leaving doesn't stop it (section 28.4). Against the second API,
/// which has the chat on with the tests' fake models.
/// </summary>
public sealed class ChatStreamEndpointTests(ApiFixture api) : ProjectApiTest(api)
{
    private const string Answers = "/api/chat/answers";
    private const string Question = "Avem vreun task despre raportul lunar?";
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(15);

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
        Model.Release();
        _chatting.Dispose();
        await base.DisposeAsync();
    }

    /// <summary>The question, asking for the answer as it flows; the response comes back as soon as it begins.</summary>
    private async Task<HttpResponseMessage> Flow(string token, object body, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Answers) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        return await _chatting.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private async Task<HttpResponseMessage> Stop(string token, Guid answerId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Answers}/{answerId}/stop");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _chatting.SendAsync(request);
    }

    private static async Task<T> Eventually<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var giveUp = DateTime.UtcNow + _patience;
        while (true)
        {
            var value = await read();
            if (done(value) || DateTime.UtcNow > giveUp)
            {
                return value;
            }

            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task Ask_AcceptingEvents_SendsTheId_EachPiece_AndTheWholeAnswer_InOrder()
    {
        var token = await TokenWith(Permissions.ChatUse);
        Model.AnswerInPieces("Da, ", "avem ", "un raport.");

        using var response = await Flow(token, new { question = Question });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/event-stream");
        response.Headers.GetValues("X-Accel-Buffering").Should().Equal("no");
        response.Headers.CacheControl!.NoCache.Should().BeTrue();
        await using var events = await EventStream.Of(response);
        var all = await events.ToEnd();
        all.Select(heard => heard.Name).Should().Equal("started", "text", "text", "text", "answer");
        all[0].Data.GetProperty("answerId").GetGuid().Should().NotBeEmpty();
        all.Skip(1).Take(3).Select(heard => heard.Data.GetProperty("text").GetString()).Should().Equal("Da, ", "avem ", "un raport.");
        var answer = all[^1].Data;
        answer.GetProperty("text").GetString().Should().Be("Da, avem un raport.");
        answer.GetProperty("outcome").GetString().Should().Be("Answered");
        answer.GetProperty("model").GetProperty("id").GetString().Should().Be(FakeChatModel.DefaultId);
        await using var db = Api.Postgres.CreateContext();
        (await db.ChatQuestions.SingleAsync()).ConversationId.Should().Be(answer.GetProperty("conversationId").GetGuid());
    }

    // The point of it all: a piece reaches the asker while the model is still writing.
    [Fact]
    public async Task Ask_AcceptingEvents_GivesAPiece_WhileTheModelIsStillWriting()
    {
        var token = await TokenWith(Permissions.ChatUse);
        Model.Hold().AnswerInPieces("Primul. ", "Al doilea.");

        using var response = await Flow(token, new { question = Question });
        await using var events = await EventStream.Of(response);

        (await events.Next()).Name.Should().Be("started");
        var first = await events.Next();
        (first.Name, first.Data.GetProperty("text").GetString()).Should().Be(("text", "Primul. "));
        Model.Release();
        (await events.ToEnd()).Select(heard => heard.Name).Should().Equal("text", "answer");
    }

    [Fact]
    public async Task Ask_AcceptingEvents_RefusedBeforeTheAnswer_GetsItsStatus_AsWithoutThem()
    {
        var token = await TokenWith(Permissions.ChatUse);

        using var response = await Flow(token, new { question = Question, conversationId = Guid.CreateVersion7() });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await CodeFrom(response)).Should().Be("Chat.ConversationNotFound");
        Model.Calls.Should().BeEmpty();
    }

    // SPEC section 28.5: as before the answer flowed, nothing is saved, and the asker gets the failure's code.
    [Fact]
    public async Task Ask_AcceptingEvents_WhenTheModelBreaksInTheMiddle_EndsWithTheError_AndSavesNothing()
    {
        var token = await TokenWith(Permissions.ChatUse);
        Model.BreakAfter("Da, ");

        using var response = await Flow(token, new { question = Question });

        await using var events = await EventStream.Of(response);
        var all = await events.ToEnd();
        all.Select(heard => heard.Name).Should().Equal("started", "text", "error");
        var problem = all[^1].Data;
        problem.GetProperty("status").GetInt32().Should().Be(503);
        problem.GetProperty("code").GetString().Should().Be("Chat.ModelFailed");
        problem.TryGetProperty("traceId", out _).Should().BeTrue();
        await using var db = Api.Postgres.CreateContext();
        (await db.ChatQuestions.CountAsync()).Should().Be(0);
    }

    // SPEC section 28.3: what came stays and is saved, with its call's cost.
    [Fact]
    public async Task StopAnswer_InTheMiddle_EndsItWithWhatCame_SavedAsStopped()
    {
        var token = await TokenWith(Permissions.ChatUse);
        Model.Hold().AnswerInPieces("Primul. ", "Al doilea.");
        using var response = await Flow(token, new { question = Question });
        await using var events = await EventStream.Of(response);
        var answerId = (await events.Next()).Data.GetProperty("answerId").GetGuid();
        (await events.Next()).Name.Should().Be("text");

        using var stopped = await Stop(token, answerId);

        stopped.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var end = (await events.ToEnd()).Should().ContainSingle().Subject;
        end.Name.Should().Be("answer");
        end.Data.GetProperty("outcome").GetString().Should().Be("Stopped");
        end.Data.GetProperty("text").GetString().Should().Be("Primul. ");
        await using var db = Api.Postgres.CreateContext();
        (await db.ChatQuestions.SingleAsync()).Should().BeEquivalentTo(new { Answer = "Primul. ", Outcome = ChatOutcome.Stopped });
        (await db.ChatCalls.SingleAsync()).OutputTokens.Should().Be(FakeChatModel.TokensOf("Primul. "));
    }

    [Fact]
    public async Task StopAnswer_OfSomeoneElsesAnswer_Returns404_AndStopsNothing()
    {
        var token = await TokenWith(Permissions.ChatUse);
        var someoneElse = await TokenWith(Permissions.ChatUse);
        Model.Hold().AnswerInPieces("Primul. ", "Al doilea.");
        using var response = await Flow(token, new { question = Question });
        await using var events = await EventStream.Of(response);
        var answerId = (await events.Next()).Data.GetProperty("answerId").GetGuid();
        (await events.Next()).Name.Should().Be("text");

        using var refused = await Stop(someoneElse, answerId);

        refused.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeFrom(refused)).Should().Be("Chat.AnswerNotFound");
        Model.Release();
        var end = (await events.ToEnd())[^1];
        end.Data.GetProperty("outcome").GetString().Should().Be("Answered");
    }

    [Fact]
    public async Task StopAnswer_OfAnAnswerThatEnded_Returns404()
    {
        var token = await TokenWith(Permissions.ChatUse);
        Model.Answer("Gata.");
        using var response = await Flow(token, new { question = Question });
        await using var events = await EventStream.Of(response);
        var answerId = (await events.Next()).Data.GetProperty("answerId").GetGuid();
        await events.ToEnd();

        using var late = await Stop(token, answerId);

        late.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeFrom(late)).Should().Be("Chat.AnswerNotFound");
    }

    [Fact]
    public async Task StopAnswer_WithoutChatUse_Returns403()
    {
        var token = await TokenWith();

        using var response = await Stop(token, Guid.CreateVersion7());

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // SPEC section 28.4: only the stop stops it; the asker leaving doesn't, and the answer is in the conversation after.
    [Fact]
    public async Task Ask_AcceptingEvents_WhenTheAskerLeaves_GoesOnToTheEnd_AndIsSaved()
    {
        var token = await TokenWith(Permissions.ChatUse);
        Model.Hold().AnswerInPieces("Primul. ", "Al doilea.");
        using var leaving = new CancellationTokenSource();
        var response = await Flow(token, new { question = Question }, leaving.Token);
        var events = await EventStream.Of(response);
        (await events.Next()).Name.Should().Be("started");
        (await events.Next()).Name.Should().Be("text");

        await leaving.CancelAsync();
        await events.DisposeAsync();
        response.Dispose();
        Model.Release();

        var saved = await Eventually(
            async () =>
            {
                await using var db = Api.Postgres.CreateContext();
                return await db.ChatQuestions.ToListAsync();
            },
            questions => questions.Count > 0);
        saved.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Answer = "Primul. Al doilea.", Outcome = ChatOutcome.Answered });
        var logs = await Eventually(
            () => Task.FromResult(Api.Searching.Logs.Events.Select(entry => entry.RenderMessage(null)).ToList()),
            messages => messages.Any(message => message.StartsWith("The asker left", StringComparison.Ordinal)));
        logs.Should().Contain(message => message.StartsWith("The asker left while the chat's answer flowed", StringComparison.Ordinal));
    }

    /// <summary>The server-sent events of a response, read one by one: each an event's name and its data's JSON.</summary>
    private sealed class EventStream : IAsyncDisposable
    {
        private readonly StreamReader _reader;

        private EventStream(Stream body) => _reader = new StreamReader(body, Encoding.UTF8);

        public static async Task<EventStream> Of(HttpResponseMessage response) => new(await response.Content.ReadAsStreamAsync());

        /// <summary>The next event, or none at the end of the stream.</summary>
        public async Task<(string Name, JsonElement Data)> Next() =>
            await TryNext() ?? throw new InvalidOperationException("The stream ended before another event.");

        public async Task<List<(string Name, JsonElement Data)>> ToEnd()
        {
            List<(string Name, JsonElement Data)> all = [];
            while (await TryNext() is { } next)
            {
                all.Add(next);
            }

            return all;
        }

        public ValueTask DisposeAsync()
        {
            _reader.Dispose();
            return ValueTask.CompletedTask;
        }

        private async Task<(string Name, JsonElement Data)?> TryNext()
        {
            string? name = null;
            string? data = null;
            while (await _reader.ReadLineAsync().WaitAsync(_patience) is { } line)
            {
                if (line.Length == 0)
                {
                    if (name is not null)
                    {
                        using var json = JsonDocument.Parse(data ?? "{}");
                        return (name, json.RootElement.Clone());
                    }

                    continue;
                }

                if (line.StartsWith("event: ", StringComparison.Ordinal))
                {
                    name = line["event: ".Length..];
                }
                else if (line.StartsWith("data: ", StringComparison.Ordinal))
                {
                    data = line["data: ".Length..];
                }
            }

            return null;
        }
    }
}
