using Kanabol.Application.Abstractions;

namespace Kanabol.Tests.Shared.Fakes;

/// <summary>
/// The chat model the tests use, since CI has no keys (SPEC section 20.6). It understands nothing: it gives the
/// replies a test lined up, in order, and keeps each request, so a test sees what the model was sent. It counts
/// tokens the way FakeEmbeddingModel does, so a test sees them grow with each round. It fails on demand, as the
/// provider would when it's down. Like the provider, it refuses a conversation that breaks the rules of tool use:
/// a reply given back changed, a tool call left without its result, a result nobody asked for. Told to, it keeps the
/// instructions and the tools in a prompt cache, as the Claude API does with the mark AnthropicChatModel puts at
/// their end.
/// </summary>
public sealed class FakeChatModel(string name = FakeChatModel.DefaultName) : IChatModel
{
    public const string DefaultName = "fake-chat-model";

    /// <summary>The prices the tests turn the chat on with, claude-opus-5-5's, so a test can work out what a call cost.</summary>
    public const decimal InputUsdPerMillionTokens = 4m;

    public const decimal OutputUsdPerMillionTokens = 20m;

    /// <summary>Writing into the prompt cache for five minutes, and reading from it, at claude-opus-5-5's prices too.</summary>
    public const decimal CacheWriteUsdPerMillionTokens = 5m;

    public const decimal CacheReadUsdPerMillionTokens = 0.2m;

    /// <summary>
    /// The monthly limit the tests turn the chat on with, in dollars (SPEC section 23.5): far above what this model's
    /// calls cost, so only a test that writes this much reaches it.
    /// </summary>
    public const decimal MonthlyLimitUsd = 10m;

    private readonly Queue<Func<ChatRequest, ChatReply>> _script = new();
    private readonly List<ChatRequest> _calls = [];
    private readonly List<ChatReply> _given = [];
    private readonly HashSet<string> _cached = new(StringComparer.Ordinal);
    private bool _caching;
    private Exception? _failure;
    private int _failingFrom;
    private int _toolCalls;

    public string Name { get; } = name;

    /// <summary>Each request, in order, as it was when it came.</summary>
    public IReadOnlyList<ChatRequest> Calls => _calls;

    /// <summary>The next reply asks for these tools, each with its arguments as JSON, and writes no text.</summary>
    public FakeChatModel AskFor(params (string Tool, string Arguments)[] tools)
    {
        _script.Enqueue(request =>
        {
            ChatToolCall[] calls = [.. tools.Select(tool => new ChatToolCall($"call-{++_toolCalls}", tool.Tool, tool.Arguments))];
            return Reply(request, ChatEnd.AskedForTools, "", calls);
        });
        return this;
    }

    /// <summary>The next reply is this text, whole.</summary>
    public FakeChatModel Answer(string text) => Then(ChatEnd.Answered, text);

    /// <summary>The next reply is this text, stopped at the token limit.</summary>
    public FakeChatModel CutShort(string text) => Then(ChatEnd.CutShort, text);

    /// <summary>The next request is declined, as by the provider's own checks.</summary>
    public FakeChatModel Refuse() => Then(ChatEnd.Refused, "");

    /// <summary>
    /// Every call fails, until Recover, with a ChatFailedException unless another is given: from now on, or after
    /// the given number of calls that still answer, as the provider going down between two rounds.
    /// </summary>
    public FakeChatModel Fail(Exception? failure = null, int afterCalls = 0)
    {
        _failure = failure ?? new ChatFailedException("The fake model was told to fail.");
        _failingFrom = _calls.Count + afterCalls;
        return this;
    }

    public FakeChatModel Recover()
    {
        _failure = null;
        return this;
    }

    /// <summary>
    /// From now on it keeps the instructions and the tools in a prompt cache, as the provider does: the first request
    /// that carries them writes them into it, and every later one with the very same instructions and tools reads them
    /// from it, the next question's too. Only the messages are read at the input price, then. Its cache never expires.
    /// </summary>
    public FakeChatModel Caching()
    {
        _caching = true;
        return this;
    }

    /// <summary>About one token per four characters, at least one per text, as the real models count.</summary>
    public static int TokensOf(string text) => Math.Max(1, (text.Length + 3) / 4);

    /// <summary>What every call of a question starts with, the same each round: the instructions and the tools.</summary>
    public static int PrefixTokensOf(ChatRequest request) =>
        TokensOf(request.Instructions)
        + request.Tools.Sum(tool => TokensOf(tool.Name) + TokensOf(tool.Description) + TokensOf(tool.ParametersSchema));

    /// <summary>Everything a request carries: the instructions, the tools and every message so far.</summary>
    public static int InputTokensOf(ChatRequest request) =>
        PrefixTokensOf(request)
        + request.Messages.Sum(message => message switch
        {
            ChatMessage.FromPerson person => TokensOf(person.Text),
            ChatMessage.FromModel model => OutputTokensOf(model.Reply.Text, model.Reply.ToolCalls),
            ChatMessage.ToolResults results => results.Results.Sum(result => TokensOf(result.Content)),
            _ => 0,
        });

    /// <summary>What a reply writes: its text and the tools it asks for.</summary>
    public static int OutputTokensOf(string text, IReadOnlyList<ChatToolCall> toolCalls) =>
        (text.Length == 0 ? 0 : TokensOf(text)) + toolCalls.Sum(call => TokensOf(call.Name) + TokensOf(call.Arguments));

    public Task<ChatReply> AskAsync(ChatRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _calls.Add(request with { Messages = [.. request.Messages], Tools = [.. request.Tools] });
        if (_failure is not null && _calls.Count > _failingFrom)
        {
            throw _failure;
        }

        Check(request);
        if (!_script.TryDequeue(out var next))
        {
            throw new InvalidOperationException(
                $"The fake chat model was asked {_calls.Count} times, and the test lined up only {_calls.Count - 1} replies.");
        }

        var reply = next(request);
        _given.Add(reply);
        return Task.FromResult(reply);
    }

    private FakeChatModel Then(ChatEnd end, string text)
    {
        _script.Enqueue(request => Reply(request, end, text, []));
        return this;
    }

    private ChatReply Reply(ChatRequest request, ChatEnd end, string text, IReadOnlyList<ChatToolCall> toolCalls)
    {
        var (input, written, read) = (InputTokensOf(request), 0, 0);
        if (_caching)
        {
            // The cache holds what the request starts with, byte for byte: a single change in it is a new entry.
            var prefix = PrefixTokensOf(request);
            var key = string.Join('\n', [request.Instructions, .. request.Tools.Select(tool => $"{tool.Name}\n{tool.Description}\n{tool.ParametersSchema}")]);
            (written, read) = _cached.Add(key) ? (prefix, 0) : (0, prefix);
            input -= prefix;
        }

        return new(
            end,
            text,
            toolCalls,
            Name,
            input,
            OutputTokensOf(text, toolCalls),
            CacheWriteTokens: written,
            CacheReadTokens: read,
            ProviderContent: $"fake-content-{_given.Count + 1}");
    }

    // The rules the provider answers 400 to, so a loop that breaks them fails in a test and not in production.
    private void Check(ChatRequest request)
    {
        var messages = request.Messages;
        if (messages.Count == 0 || messages[0] is not ChatMessage.FromPerson)
        {
            throw Refusal("the conversation doesn't start with the person's message");
        }

        if (messages[^1] is ChatMessage.FromModel)
        {
            throw Refusal("the conversation ends with the model's own reply");
        }

        for (var i = 0; i < messages.Count; i++)
        {
            IReadOnlyList<string> asked = i > 0 && messages[i - 1] is ChatMessage.FromModel before
                ? [.. before.Reply.ToolCalls.Select(call => call.Id)]
                : [];
            switch (messages[i])
            {
                case ChatMessage.FromModel model when !_given.Any(given => ReferenceEquals(given, model.Reply)):
                    throw Refusal("a reply of the model was given back changed");
                case ChatMessage.ToolResults results when !results.Results.Select(result => result.CallId).Order().SequenceEqual(asked.Order()):
                    throw Refusal("the tool results don't match the tool calls of the reply before them");
                case not ChatMessage.ToolResults when asked.Count > 0:
                    throw Refusal("a tool call was left without its result");
                default:
                    break;
            }
        }
    }

    private static ChatFailedException Refusal(string why) =>
        new($"The fake model refused the call with status 400: {why}.");
}
