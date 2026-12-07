using System.Globalization;
using System.Runtime.CompilerServices;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Infrastructure.Chat;
using Kanabol.Infrastructure.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace Kanabol.Api.Tests.Chat;

/// <summary>
/// The one conversation with the real chat models, by hand and outside CI (SPEC sections 20.6 and 25.3): it runs only
/// with KANABOL_CLAUDE_PROBE=1, the Chat:Anthropic:ApiKey user secret of kanabol-api and at least one model in
/// Chat:Models, from the API's appsettings.Development.local.json, the user secrets or the environment, and is skipped
/// otherwise, which CI, with no keys, always is. It runs once on each model, with that model's effort and prices. It
/// sends what the application sends, today's instructions and the five tools, so the prompt cache works as it does
/// there (section 23.7): each model has its own, and a question's first call writes them into it, or reads them if a
/// call of the last five minutes to that model, the application's included, wrote or read them; its next rounds read
/// them, and so does the next question. That one comes in the same conversation, with the first question and its
/// answer as history (section 26.7), whose own mark writes them into the cache, and it is asked twice, so the second
/// time reads the history too. The tools' results are made up here. A second test reads the same question as it's
/// written (section 28) and its last round again, stopped after the third piece, for the stopped call's tokens. Four or five calls on each model, a few cents on
/// Opus and less on the others; it prints each call's tokens apart by price, and what they cost with the cache and
/// without it. From backend/:
/// KANABOL_CLAUDE_PROBE=1 dotnet test tests/Kanabol.Api.Tests --filter AnthropicChatModelProbe --logger "console;verbosity=detailed"
/// </summary>
public sealed class AnthropicChatModelProbe(ITestOutputHelper output)
{
    private const string Question = "Am uitat parola și nu mai pot intra în cont. Avem vreun task despre asta?";

    private const string NextQuestion = "Ce task-uri avem despre emailurile care nu ajung?";

    /// <summary>
    /// The calls of the first question, at most: on the real model a question has taken two calls, rarely three, and
    /// each call costs. The application allows more (Chat:MaxToolRounds).
    /// </summary>
    private const int MaxRounds = 3;

    /// <summary>The fewest tokens the API keeps in the cache for each of the 5.5 models; with fewer, it caches nothing.</summary>
    private const int CacheMinimum = 512;

    private const string Found =
        """[{"key":"DEMO-11","title":"Resetarea parolei nu trimite emailul","project":"Suport","column":"În lucru"},"""
        + """{"key":"DEMO-30","title":"Cont blocat după cinci încercări greșite","project":"Magazin","column":"De făcut"}]""";

    private const string NotInTheProbe = """{"error":"not_in_probe","message":"Unealta asta nu dă nimic în probă; răspunde din căutare."}""";

    // The tools in the order the application offers them, so the cached part is the same as there.
    private static readonly ChatTool[] _tools = [SearchTasksTool.Definition, ReportTool.Definition, CountTasksTool.Definition, GetTaskTool.Definition, EstimateTaskTool.Definition];

    /// <summary>The id of each model of Chat:Models, in their order, one run of the probe each.</summary>
    public static TheoryData<string> Models() => [.. ClaudeProbeTheoryAttribute.Models().Select(model => model.Id)];

    [ClaudeProbeTheory]
    [MemberData(nameof(Models))]
    public async Task RealModel_AnswersFromTheTools_ReadingTheInstructionsAndTheToolsFromThePromptCache(string id)
    {
        var settings = ClaudeProbeTheoryAttribute.Settings();
        var chosen = ClaudeProbeTheoryAttribute.Models().Single(model => model.Id == id);
        var model = new AnthropicChatModel(
            Options.Create(new ChatOptions { Enabled = true }),
            Options.Create(new AnthropicChatOptions { ApiKey = settings["Chat:Anthropic:ApiKey"]! }));
        var instructions = ChatInstructions.For(DateOnly.FromDateTime(DateTime.Now));
        List<ChatMessage> messages = [new ChatMessage.FromPerson(Question)];
        List<ChatReply> rounds = [];
        output.WriteLine($"{chosen.Name} ({chosen.Id}), effort {chosen.Effort}");

        while (true)
        {
            var reply = await model.AskAsync(new ChatRequest(chosen.Id, chosen.Effort, instructions, [], messages, _tools), CancellationToken.None);
            rounds.Add(reply);
            Show($"Question 1, round {rounds.Count}", reply, chosen);
            if (reply.End != ChatEnd.AskedForTools || rounds.Count == MaxRounds)
            {
                break;
            }

            messages.Add(new ChatMessage.FromModel(reply));
            messages.Add(new ChatMessage.ToolResults([.. reply.ToolCalls.Select(ResultOf)]));
        }

        var nextQuestion = new ChatRequest(
            chosen.Id, chosen.Effort, instructions, [new ChatTurn(Question, rounds[^1].Text)], [new ChatMessage.FromPerson(NextQuestion)], _tools);
        var next = await model.AskAsync(nextQuestion, CancellationToken.None);
        Show("Question 2, after question 1 as history, round 1", next, chosen);
        var again = await model.AskAsync(nextQuestion, CancellationToken.None);
        Show("Question 2, asked again", again, chosen);
        List<ChatReply> calls = [.. rounds, next, again];
        output.WriteLine(
            $"Total: {calls.Sum(call => call.ReadTokens)} tokens read, {calls.Sum(call => call.CacheReadTokens)} of them from the cache and "
            + $"{calls.Sum(call => call.CacheWriteTokens)} into it, {calls.Sum(call => call.OutputTokens)} written; "
            + $"{Dollars(calls.Sum(call => Cost(call, chosen)))} with the cache, {Dollars(calls.Sum(call => CostWithoutCache(call, chosen)))} without it");
        if (rounds[0].CacheReadTokens > 0)
        {
            output.WriteLine(
                "The cache was warm, from a call to this model in the last five minutes, so this run wrote nothing into it and "
                + "its costs leave out the write: run it again five minutes after the last call to see it.");
        }

        // The cache first, which is what this probe is for, then the tool request and the answer, which the earlier
        // probes held.
        var cached = rounds[0].CacheWriteTokens + rounds[0].CacheReadTokens;
        cached.Should().BeGreaterThan(
            CacheMinimum,
            "the instructions and the tools are past the cache's minimum: the first call writes them, or reads them if a call "
            + "in the last five minutes, the application's included, wrote or read them");
        rounds.Skip(1).Should().OnlyContain(
            call => call.CacheReadTokens == cached && call.CacheWriteTokens == 0,
            "every later call starts with the same instructions and tools, and reads them from the cache");
        next.CacheReadTokens.Should().Be(cached, "the next question starts with the same instructions and tools");
        next.CacheWriteTokens.Should().BePositive("the history's mark writes the first question and its answer into the cache");
        again.Should().BeEquivalentTo(
            new { CacheReadTokens = cached + next.CacheWriteTokens, CacheWriteTokens = 0 },
            "the same history again is read from the cache, after the instructions and the tools");
        rounds[0].End.Should().Be(ChatEnd.AskedForTools, "the instructions tell it to ask for a tool before it answers");
        rounds[1].ReadTokens.Should().BeGreaterThan(rounds[0].ReadTokens, "the second call carries the whole conversation again");
        rounds[^1].End.Should().Be(ChatEnd.Answered);
        rounds[^1].Text.Should().Contain("DEMO-11", "the answer names the tasks it leans on");
    }

    /// <summary>
    /// The same question read as it's written (SPEC section 28), then its last round again, stopped after its third
    /// piece: two or three calls on each model, and the stopped one's written tokens are counted from its text, so the
    /// run prints them to be set beside the Console's for that minute.
    /// </summary>
    [ClaudeProbeTheory]
    [MemberData(nameof(Models))]
    public async Task RealModel_WritesTheAnswerInPieces_AndStopsWhereItIsStopped(string id)
    {
        const int StopAfter = 3;
        var settings = ClaudeProbeTheoryAttribute.Settings();
        var chosen = ClaudeProbeTheoryAttribute.Models().Single(model => model.Id == id);
        var model = new AnthropicChatModel(
            Options.Create(new ChatOptions { Enabled = true }),
            Options.Create(new AnthropicChatOptions { ApiKey = settings["Chat:Anthropic:ApiKey"]! }));
        var instructions = ChatInstructions.For(DateOnly.FromDateTime(DateTime.Now));
        List<ChatMessage> messages = [new ChatMessage.FromPerson(Question)];
        List<string> pieces = [];
        using var stop = new CancellationTokenSource();
        output.WriteLine($"{chosen.Name} ({chosen.Id}), effort {chosen.Effort}, streamed");

        ChatRequest last;
        ChatReply reply;
        var rounds = 0;
        while (true)
        {
            pieces.Clear();
            last = new ChatRequest(chosen.Id, chosen.Effort, instructions, [], [.. messages], _tools);
            reply = await model.StreamAsync(last, Listening(pieces, 0), CancellationToken.None);
            Show($"Round {++rounds}, {pieces.Count} pieces", reply, chosen);
            if (reply.End != ChatEnd.AskedForTools || rounds == MaxRounds)
            {
                break;
            }

            messages.Add(new ChatMessage.FromModel(reply));
            messages.Add(new ChatMessage.ToolResults([.. reply.ToolCalls.Select(ResultOf)]));
        }

        List<string> before = [];
        var stopped = await model.StreamAsync(last, Listening(before, StopAfter), CancellationToken.None);
        Show($"The last round again, stopped after piece {StopAfter}", stopped, chosen);
        output.WriteLine(
            "Its written tokens are counted from its text, one for every three characters, without the thinking: "
            + "set them beside the Console's for this minute.");

        reply.End.Should().Be(ChatEnd.Answered);
        pieces.Should().HaveCountGreaterThan(StopAfter, "the answer comes as it's written, in many pieces");
        string.Concat(pieces).Should().Be(reply.Text, "the pieces are the whole text, in order");
        stopped.End.Should().Be(ChatEnd.Stopped, "the same round writes an answer again, and is stopped after its third piece");
        stopped.Text.Should().Be(string.Concat(before), "a stopped reply keeps what came");
        stopped.ReadTokens.Should().BePositive("what was read is known from the stream's first event");

        // Each piece kept, and the stop asked for at piece stopAfter; 0 never stops.
        ChatListener Listening(List<string> kept, int stopAfter) =>
            new(piece =>
            {
                kept.Add(piece);
                if (kept.Count == stopAfter)
                {
                    stop.Cancel();
                }

                return ValueTask.CompletedTask;
            }, stop.Token);
    }

    private static ChatToolResult ResultOf(ChatToolCall call) =>
        call.Name == SearchTasksTool.Name ? new(call.Id, Found) : new(call.Id, NotInTheProbe, Failed: true);

    private static decimal Cost(ChatReply reply, ChatModelOptions model) =>
        model.CostOf(reply.InputTokens, reply.OutputTokens, reply.CacheWriteTokens, reply.CacheReadTokens);

    // The same tokens, every one read at the input price, as before the cache.
    private static decimal CostWithoutCache(ChatReply reply, ChatModelOptions model) => model.CostOf(reply.ReadTokens, reply.OutputTokens, 0, 0);

    private static string Dollars(decimal cost) => cost.ToString("0.000000 $", CultureInfo.InvariantCulture);

    private void Show(string call, ChatReply reply, ChatModelOptions model)
    {
        output.WriteLine(
            $"{call}: {reply.End}, answered by {reply.Model}, {reply.ReadTokens} tokens read: {reply.InputTokens} at the input price, "
            + $"{reply.CacheWriteTokens} into the cache, {reply.CacheReadTokens} from it; {reply.OutputTokens} written; "
            + $"{Dollars(Cost(reply, model))}, {Dollars(CostWithoutCache(reply, model))} without the cache");
        foreach (var asked in reply.ToolCalls)
        {
            output.WriteLine($"  asks for {asked.Name} with {asked.Arguments}");
        }

        if (reply.Text.Length > 0)
        {
            output.WriteLine(reply.Text);
        }
    }
}

/// <summary>
/// Skips the probe unless KANABOL_CLAUDE_PROBE=1, the key's user secret is there and Chat:Models has a model. The
/// models and their prices aren't secret, so they come from the API's appsettings.Development.local.json, as when it
/// runs, or else from the user secrets or the environment, whichever has them.
/// </summary>
public sealed class ClaudeProbeTheoryAttribute : TheoryAttribute
{
    public ClaudeProbeTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("KANABOL_CLAUDE_PROBE") != "1")
        {
            Skip = "Calls the real chat models: run it by hand with KANABOL_CLAUDE_PROBE=1.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Settings()["Chat:Anthropic:ApiKey"]))
        {
            Skip = "The kanabol-api user secrets have no Chat:Anthropic:ApiKey.";
            return;
        }

        if (Models().Count == 0)
        {
            Skip = "Chat:Models has no model: appsettings.Development.local.json, the user secrets and the environment have none.";
        }
    }

    public static IConfiguration Settings() => new ConfigurationBuilder()
        .AddJsonFile(LocalSettings(), optional: true)
        .AddUserSecrets("kanabol-api")
        .AddEnvironmentVariables()
        .Build();

    /// <summary>The models of Chat:Models, in their order, without the empty ones.</summary>
    public static IReadOnlyList<ChatModelOptions> Models() =>
        new ChatOptions { Models = Settings().GetSection("Chat:Models").Get<List<ChatModelOptions>>() ?? [] }.AvailableModels;

    // The API's own file, found from this source file, since the probe runs only on the machine that has both.
    private static string LocalSettings([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src", "Kanabol.Api", "appsettings.Development.local.json"));
}
