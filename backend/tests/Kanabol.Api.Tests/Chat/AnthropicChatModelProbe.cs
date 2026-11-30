using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat;
using Kanabol.Infrastructure.Chat;
using Kanabol.Infrastructure.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace Kanabol.Api.Tests.Chat;

/// <summary>
/// The one conversation with the real chat model, by hand and outside CI (SPEC section 20.6): it runs only with
/// KANABOL_CLAUDE_PROBE=1 and the Chat:Anthropic:ApiKey user secret of kanabol-api, and is skipped otherwise,
/// which CI, with no keys, always is. Two calls: the question with one tool, then the same conversation with the
/// tool's results, made up here. It costs about two cents. From backend/:
/// KANABOL_CLAUDE_PROBE=1 dotnet test tests/Kanabol.Api.Tests --filter AnthropicChatModelProbe --logger "console;verbosity=detailed"
/// </summary>
public sealed class AnthropicChatModelProbe(ITestOutputHelper output)
{
    private const string Instructions =
        "Răspunzi unui coleg din echipă, care caută task-uri în aplicația echipei. Răspunzi doar din ce întoarce unealta "
        + "search_tasks și numești cheile task-urilor pe care te sprijini. Dacă unealta nu întoarce nimic potrivit, spui "
        + "că n-ai găsit. Răspunzi în română, scurt.";

    private const string Found =
        """[{"key":"DEMO-11","title":"Resetarea parolei nu trimite emailul","project":"Suport","column":"În lucru"},"""
        + """{"key":"DEMO-30","title":"Cont blocat după cinci încercări greșite","project":"Magazin","column":"De făcut"}]""";

    private static readonly ChatTool _search = new(
        "search_tasks",
        "Caută task-uri după înțeles. Primește un text care descrie ce se caută și întoarce cele mai apropiate task-uri.",
        """{"type":"object","properties":{"query":{"type":"string","description":"Ce se caută, scris ca titlul unui task"}},"required":["query"]}""");

    [ClaudeProbeFact]
    public async Task RealModel_AsksForTheTool_ThenAnswersFromItsResults()
    {
        var settings = ClaudeProbeFactAttribute.Settings();
        var model = new AnthropicChatModel(
            Options.Create(new ChatOptions { Enabled = true, Model = settings["Chat:Model"] ?? "claude-opus-5-5" }),
            Options.Create(new AnthropicChatOptions { ApiKey = settings["Chat:Anthropic:ApiKey"]! }));
        List<ChatMessage> messages = [new ChatMessage.FromPerson("Am uitat parola și nu mai pot intra în cont. Avem vreun task despre asta?")];

        var first = await model.AskAsync(new ChatRequest(Instructions, messages, [_search]), CancellationToken.None);
        Show("Round 1", first);
        first.End.Should().Be(ChatEnd.AskedForTools, "the instructions tell it to answer only from the tool");
        first.ToolCalls.Should().NotBeEmpty().And.OnlyContain(call => call.Name == "search_tasks");

        messages.Add(new ChatMessage.FromModel(first));
        messages.Add(new ChatMessage.ToolResults([.. first.ToolCalls.Select(call => new ChatToolResult(call.Id, Found))]));
        var second = await model.AskAsync(new ChatRequest(Instructions, messages, [_search]), CancellationToken.None);
        Show("Round 2", second);

        second.End.Should().Be(ChatEnd.Answered);
        second.Text.Should().Contain("DEMO-11", "the answer names the tasks it leans on");
        second.InputTokens.Should().BeGreaterThan(first.InputTokens, "the second call carries the whole conversation again");
        first.OutputTokens.Should().BePositive();
        output.WriteLine($"Total: {first.InputTokens + second.InputTokens} tokens read, {first.OutputTokens + second.OutputTokens} written");
    }

    private void Show(string round, ChatReply reply)
    {
        output.WriteLine($"{round}: {reply.End}, answered by {reply.Model}, {reply.InputTokens} tokens read, {reply.OutputTokens} written");
        foreach (var call in reply.ToolCalls)
        {
            output.WriteLine($"  asks for {call.Name} with {call.Arguments}");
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
