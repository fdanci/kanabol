using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat;

namespace Kanabol.Tests.Shared.Fakes;

/// <summary>
/// The chat models the tests use, since CI has no keys (SPEC sections 20.6 and 25.9). It understands nothing: it gives
/// the replies a test lined up, in order, and keeps each request, the model and the effort asked included, so a test
/// sees what was sent and to which model. Each reply names the model asked, as the provider does. It counts tokens
/// the way FakeEmbeddingModel does, so a test sees them grow with each round. It fails on demand, as the provider
/// would when it's down. Like the provider, it refuses a conversation that breaks the rules of tool use: a reply given
/// back changed or to another model, a tool call left without its result, a result nobody asked for. Told to, it keeps
/// the instructions and the tools in a prompt cache of each model, as the Claude API does with the mark
/// AnthropicChatModel puts at their end, and the conversation's history after them, with the second mark. Read as it's
/// written (SPEC section 28), it gives a reply's text in the pieces a test lined up, or whole, and stops as the
/// provider does: what came stays, with a count of its tokens. It can hold after the first piece, until the test stops
/// or releases it, and break off after some pieces, as a provider failing in the middle of a reply.
/// </summary>
public sealed class FakeChatModel : IChatModel
{
    /// <summary>The id of the one model the tests turn the chat on with, unless a test lists others.</summary>
    public const string DefaultId = "fake-chat-model";

    /// <summary>The name the pages show for it.</summary>
    public const string DefaultName = "Fake";

    public const string DefaultEffort = "medium";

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

    /// <summary>How long a held reply waits for the test before it fails it, so a test that forgets doesn't hang.</summary>
    public static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(30);

    private readonly Queue<Line> _script = new();
    private readonly List<ChatRequest> _calls = [];
    private readonly List<ChatReply> _given = [];
    private readonly HashSet<string> _cached = new(StringComparer.Ordinal);
    private bool _caching;
    private Exception? _failure;
    private int _failingFrom;
    private int _toolCalls;
    private TaskCompletionSource? _hold;
    private TaskCompletionSource? _holding;

    /// <summary>Each request, in order, as it was when it came.</summary>
    public IReadOnlyList<ChatRequest> Calls => _calls;

    /// <summary>
    /// An item of Chat:Models, as the tests configure one: the default model unless told otherwise, with the prices
    /// above, which a test that lists several models changes as it needs.
    /// </summary>
    public static ChatModelOptions Model(string id = DefaultId, string name = DefaultName, string effort = DefaultEffort) => new()
    {
        Id = id,
        Name = name,
        Effort = effort,
        InputUsdPerMillionTokens = InputUsdPerMillionTokens,
        OutputUsdPerMillionTokens = OutputUsdPerMillionTokens,
        CacheWriteUsdPerMillionTokens = CacheWriteUsdPerMillionTokens,
        CacheReadUsdPerMillionTokens = CacheReadUsdPerMillionTokens,
    };

    /// <summary>The next reply asks for these tools, each with its arguments as JSON, and writes no text.</summary>
    public FakeChatModel AskFor(params (string Tool, string Arguments)[] tools)
    {
        _script.Enqueue(new Line(request =>
        {
            ChatToolCall[] calls = [.. tools.Select(tool => new ChatToolCall($"call-{++_toolCalls}", tool.Tool, tool.Arguments))];
            return Reply(request, ChatEnd.AskedForTools, "", calls);
        }));
        return this;
    }

    /// <summary>
    /// The next reply writes this text and then asks for these tools, as a model saying what it's about to do; read as
    /// it's written, the text comes as one piece (SPEC section 28.1).
    /// </summary>
    public FakeChatModel SayThenAskFor(string text, params (string Tool, string Arguments)[] tools)
    {
        _script.Enqueue(new Line(request =>
        {
            ChatToolCall[] calls = [.. tools.Select(tool => new ChatToolCall($"call-{++_toolCalls}", tool.Tool, tool.Arguments))];
            return Reply(request, ChatEnd.AskedForTools, text, calls);
        }));
        return this;
    }

    /// <summary>The next reply is this text, whole.</summary>
    public FakeChatModel Answer(string text) => Then(ChatEnd.Answered, text);

    /// <summary>The next reply is these pieces put together; read as it's written, it gives them one by one.</summary>
    public FakeChatModel AnswerInPieces(params string[] pieces)
    {
        _script.Enqueue(new Line(request => Reply(request, ChatEnd.Answered, string.Concat(pieces), []), pieces));
        return this;
    }

    /// <summary>
    /// The next reply writes these pieces and then fails, as a provider going down in the middle of a reply; asked
    /// whole, it fails at once.
    /// </summary>
    public FakeChatModel BreakAfter(params string[] pieces)
    {
        _script.Enqueue(new Line(request => Reply(request, ChatEnd.Answered, string.Concat(pieces), []), pieces, Breaks: true));
        return this;
    }

    /// <summary>
    /// The next reply read as it's written waits after its first piece until the stop or Release, at most HoldLimit,
    /// so a test can stop it in the middle, or leave while it's written.
    /// </summary>
    public FakeChatModel Hold()
    {
        _hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return this;
    }

    /// <summary>The held reply goes on to its end.</summary>
    public FakeChatModel Release()
    {
        _hold?.TrySetResult();
        _holding?.TrySetResult();
        return this;
    }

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
    /// From now on it keeps the instructions and the tools in a prompt cache of each model, as the provider does: the
    /// first request to a model that carries them writes them into its cache, and every later one to that model with
    /// the very same instructions and tools reads them from it, the next question's too, while another model writes
    /// them into its own (SPEC section 25.3). The history is kept after them the same way (section 26.7): a request
    /// reads as many of its first turns as an earlier request to that model carried, after the same instructions and
    /// tools, and writes the rest. Only the question's messages are read at the input price, then. It never expires.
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

    /// <summary>The conversation's earlier questions and their answers, the same at every round of a question.</summary>
    public static int HistoryTokensOf(ChatRequest request) => TurnTokensOf(request.History);

    /// <summary>Everything a request carries: the instructions, the tools, the history and every message so far.</summary>
    public static int InputTokensOf(ChatRequest request) =>
        PrefixTokensOf(request)
        + HistoryTokensOf(request)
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
        var (line, reply) = Take(request, ct);
        return line.Breaks ? throw Broken() : Task.FromResult(reply);
    }

    public async Task<ChatReply> StreamAsync(ChatRequest request, ChatListener listener, CancellationToken ct)
    {
        var (line, reply) = Take(request, ct);
        IReadOnlyList<string> pieces = line.Pieces ?? (reply.Text.Length == 0 ? [] : [reply.Text]);
        var held = pieces.Count > 0 ? Interlocked.Exchange(ref _hold, null) : null;
        _holding = held;
        var written = "";
        foreach (var piece in pieces)
        {
            if (listener.Stop.IsCancellationRequested)
            {
                return Stopped(reply, written);
            }

            written += piece;
            await listener.Written(piece);
            if (held is not null)
            {
                await Wait(held, listener.Stop);
                held = null;
                if (listener.Stop.IsCancellationRequested)
                {
                    return Stopped(reply, written);
                }
            }
        }

        if (line.Breaks)
        {
            throw Broken();
        }

        // A stop before the reply began closes the call before anything was written; after its last piece, it's whole.
        return pieces.Count == 0 && listener.Stop.IsCancellationRequested ? Stopped(reply, "") : reply;
    }

    private static async Task Wait(TaskCompletionSource held, CancellationToken stop)
    {
        try
        {
            await held.Task.WaitAsync(HoldLimit, stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }

    // The provider counts what a stopped reply wrote only at its end, so AnthropicChatModel counts it from the text.
    private static ChatReply Stopped(ChatReply reply, string written) =>
        reply with
        {
            End = ChatEnd.Stopped,
            Text = written,
            ToolCalls = [],
            OutputTokens = written.Length == 0 ? 0 : TokensOf(written),
            ProviderContent = null,
        };

    private static ChatFailedException Broken() => new("The fake model broke off in the middle of a reply.");

    private (Line Line, ChatReply Reply) Take(ChatRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _calls.Add(request with { History = [.. request.History], Messages = [.. request.Messages], Tools = [.. request.Tools] });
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

        var reply = next.Reply(request);
        _given.Add(reply);
        return (next, reply);
    }

    private FakeChatModel Then(ChatEnd end, string text)
    {
        _script.Enqueue(new Line(request => Reply(request, end, text, [])));
        return this;
    }

    private ChatReply Reply(ChatRequest request, ChatEnd end, string text, IReadOnlyList<ChatToolCall> toolCalls)
    {
        var (input, written, read) = (InputTokensOf(request), 0, 0);
        if (_caching)
        {
            // Each model's cache holds what the request starts with, byte for byte: a single change in it is a new entry.
            // An entry ends at a mark: the instructions' one, or the history's, which holds every turn before it too. A
            // request reads the longest entry it starts with and writes the rest, up to its last mark.
            var prefix = PrefixTokensOf(request);
            var key = string.Join('\n', [request.Model, request.Instructions, .. request.Tools.Select(tool => $"{tool.Name}\n{tool.Description}\n{tool.ParametersSchema}")]);
            var history = HistoryTokensOf(request);
            var turns = Enumerable.Range(1, request.History.Count).LastOrDefault(count => _cached.Contains(HistoryKey(key, request.History, count)));
            read = turns > 0 ? prefix + TurnTokensOf(request.History.Take(turns)) : _cached.Contains(key) ? prefix : 0;
            written = prefix + history - read;
            _cached.Add(key);
            _cached.Add(HistoryKey(key, request.History, request.History.Count));
            input -= prefix + history;
        }

        return new(
            end,
            text,
            toolCalls,
            request.Model,
            input,
            OutputTokensOf(text, toolCalls),
            CacheWriteTokens: written,
            CacheReadTokens: read,
            ProviderContent: $"fake-content-{_given.Count + 1}");
    }

    private static int TurnTokensOf(IEnumerable<ChatTurn> turns) => turns.Sum(turn => TokensOf(turn.Question) + TokensOf(turn.Answer));

    // The entry of the instructions and the tools followed by the history's first turns; with none, the key alone.
    private static string HistoryKey(string key, IReadOnlyList<ChatTurn> history, int turns) =>
        turns == 0 ? key : string.Join('\n', [key, .. history.Take(turns).Select(turn => $"{turn.Question}\n{turn.Answer}")]);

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
                case ChatMessage.FromModel model when model.Reply.Model != request.Model:
                    // The provider ties a reply's thinking to the model that wrote it (SPEC section 25.3).
                    throw Refusal("a reply of one model was sent to another");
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

    /// <summary>A reply lined up: how it's made, the pieces it's read in, and whether it breaks off after them.</summary>
    private sealed record Line(Func<ChatRequest, ChatReply> Reply, IReadOnlyList<string>? Pieces = null, bool Breaks = false);
}
