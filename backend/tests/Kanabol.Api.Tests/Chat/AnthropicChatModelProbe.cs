using System.Globalization;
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
/// The one conversation with the real chat model, by hand and outside CI (SPEC section 20.6): it runs only with
/// KANABOL_CLAUDE_PROBE=1 and the Chat:Anthropic:ApiKey user secret of kanabol-api, and is skipped otherwise,
/// which CI, with no keys, always is. It sends what the application sends, today's instructions and the four tools,
/// so the prompt cache works as it does there (section 23.7): the question's first call writes them into the cache,
/// or reads them if a call of the last five minutes, the application's included, wrote or read them; its next rounds
/// read them, and so does the next question. The tools' results are made up here. Three or four calls, a few cents;
/// it prints each call's tokens apart by price, and what they cost with the cache and without it.
/// From backend/:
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

    /// <summary>The fewest tokens the API keeps in the cache for claude-opus-5-5; with fewer, it caches nothing.</summary>
    private const int CacheMinimum = 512;

    private const string Found =
        """[{"key":"DEMO-11","title":"Resetarea parolei nu trimite emailul","project":"Suport","column":"În lucru"},"""
        + """{"key":"DEMO-30","title":"Cont blocat după cinci încercări greșite","project":"Magazin","column":"De făcut"}]""";

    private const string NotInTheProbe = """{"error":"not_in_probe","message":"Unealta asta nu dă nimic în probă; răspunde din căutare."}""";

    // The tools in the order the application offers them, so the cached part is the same as there.
    private static readonly ChatTool[] _tools = [SearchTasksTool.Definition, ReportTool.Definition, CountTasksTool.Definition, GetTaskTool.Definition];

    // claude-opus-5-5's prices, in dollars per million tokens, read on 2026-12-02: only to print what the calls cost.
    private static readonly ChatOptions _prices = new()
    {
        InputUsdPerMillionTokens = 4m,
        OutputUsdPerMillionTokens = 20m,
        CacheWriteUsdPerMillionTokens = 5m,
        CacheReadUsdPerMillionTokens = 0.2m,
    };

    [ClaudeProbeFact]
    public async Task RealModel_AnswersFromTheTools_ReadingTheInstructionsAndTheToolsFromThePromptCache()
    {
        var settings = ClaudeProbeFactAttribute.Settings();
        var model = new AnthropicChatModel(
            Options.Create(new ChatOptions { Enabled = true, Model = settings["Chat:Model"] ?? "claude-opus-5-5" }),
            Options.Create(new AnthropicChatOptions { ApiKey = settings["Chat:Anthropic:ApiKey"]! }));
        var instructions = ChatInstructions.For(DateOnly.FromDateTime(DateTime.Now));
        List<ChatMessage> messages = [new ChatMessage.FromPerson(Question)];
        List<ChatReply> rounds = [];

        while (true)
        {
            var reply = await model.AskAsync(new ChatRequest(instructions, messages, _tools), CancellationToken.None);
            rounds.Add(reply);
            Show($"Question 1, round {rounds.Count}", reply);
            if (reply.End != ChatEnd.AskedForTools || rounds.Count == MaxRounds)
            {
                break;
            }

            messages.Add(new ChatMessage.FromModel(reply));
            messages.Add(new ChatMessage.ToolResults([.. reply.ToolCalls.Select(ResultOf)]));
        }

        var next = await model.AskAsync(new ChatRequest(instructions, [new ChatMessage.FromPerson(NextQuestion)], _tools), CancellationToken.None);
        Show("Question 2, round 1", next);
        List<ChatReply> calls = [.. rounds, next];
        output.WriteLine(
            $"Total: {calls.Sum(call => call.ReadTokens)} tokens read, {calls.Sum(call => call.CacheReadTokens)} of them from the cache and "
            + $"{calls.Sum(call => call.CacheWriteTokens)} into it, {calls.Sum(call => call.OutputTokens)} written; "
            + $"{Dollars(calls.Sum(Cost))} with the cache, {Dollars(calls.Sum(CostWithoutCache))} without it");
        if (rounds[0].CacheReadTokens > 0)
        {
            output.WriteLine(
                "The cache was warm, from a call in the last five minutes, so this run wrote nothing into it and its costs "
                + "leave out the write: run it again five minutes after the last call to see it.");
        }

        // The cache first, which is what this probe is for, then the tool request and the answer, which the earlier
        // probes held.
        var cached = rounds[0].CacheWriteTokens + rounds[0].CacheReadTokens;
        cached.Should().BeGreaterThan(
            CacheMinimum,
            "the instructions and the tools are past the cache's minimum: the first call writes them, or reads them if a call "
            + "in the last five minutes, the application's included, wrote or read them");
        rounds.Skip(1).Append(next).Should().OnlyContain(
            call => call.CacheReadTokens == cached && call.CacheWriteTokens == 0,
            "every later call starts with the same instructions and tools, and reads them from the cache");
        rounds[0].End.Should().Be(ChatEnd.AskedForTools, "the instructions tell it to ask for a tool before it answers");
        rounds[1].ReadTokens.Should().BeGreaterThan(rounds[0].ReadTokens, "the second call carries the whole conversation again");
        rounds[^1].End.Should().Be(ChatEnd.Answered);
        rounds[^1].Text.Should().Contain("DEMO-11", "the answer names the tasks it leans on");
    }

    private static ChatToolResult ResultOf(ChatToolCall call) =>
        call.Name == SearchTasksTool.Name ? new(call.Id, Found) : new(call.Id, NotInTheProbe, Failed: true);

    private static decimal Cost(ChatReply reply) =>
        _prices.CostOf(reply.InputTokens, reply.OutputTokens, reply.CacheWriteTokens, reply.CacheReadTokens);

    // The same tokens, every one read at the input price, as before the cache.
    private static decimal CostWithoutCache(ChatReply reply) => _prices.CostOf(reply.ReadTokens, reply.OutputTokens, 0, 0);

    private static string Dollars(decimal cost) => cost.ToString("0.000000 $", CultureInfo.InvariantCulture);

    private void Show(string call, ChatReply reply)
    {
        output.WriteLine(
            $"{call}: {reply.End}, answered by {reply.Model}, {reply.ReadTokens} tokens read: {reply.InputTokens} at the input price, "
            + $"{reply.CacheWriteTokens} into the cache, {reply.CacheReadTokens} from it; {reply.OutputTokens} written; "
            + $"{Dollars(Cost(reply))}, {Dollars(CostWithoutCache(reply))} without the cache");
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

/// <summary>Skips the probe unless KANABOL_CLAUDE_PROBE=1 and the key's user secret is there.</summary>
public sealed class ClaudeProbeFactAttribute : FactAttribute
{
    public ClaudeProbeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("KANABOL_CLAUDE_PROBE") != "1")
        {
            Skip = "Calls the real chat model: run it by hand with KANABOL_CLAUDE_PROBE=1.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Settings()["Chat:Anthropic:ApiKey"]))
        {
            Skip = "The kanabol-api user secrets have no Chat:Anthropic:ApiKey.";
        }
    }

    public static IConfiguration Settings() => new ConfigurationBuilder()
        .AddUserSecrets("kanabol-api")
        .AddEnvironmentVariables()
        .Build();
}
