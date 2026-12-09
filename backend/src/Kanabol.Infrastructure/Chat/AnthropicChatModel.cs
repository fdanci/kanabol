using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
using Anthropic.Models.Messages;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat;
using Kanabol.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace Kanabol.Infrastructure.Chat;

/// <summary>
/// The chat models behind the Claude API (SPEC sections 20.6 and 25.3), through the official SDK: one call per round,
/// to the model the request names and with its effort, with the instructions, the whole conversation and the tools. The reply's blocks are kept as they came in
/// ChatReply.ProviderContent and sent back the same in the next round, the model's thinking with its signature
/// included, because the API refuses a reply that was changed. The instructions carry the first mark of the prompt
/// cache (section 23.7): the API keeps everything up to it, the tools and the instructions, for five minutes, so
/// the next rounds and the next questions read them from there, for much less. The conversation's history goes
/// before the question, as earlier turns of the person and the model, and the end of its last answer carries the
/// second mark (section 26.7); without history there is no second mark. The tokens come from the answer's
/// usage, which gives them apart already: read at the input price, written into the cache, read from it, written.
/// Any failure becomes a ChatFailedException whose message has the status, never the conversation or the key. A call
/// read as it's written (SPEC section 28) is the SDK's stream, read into the same reply; a stopped one is closed, and
/// its written tokens are counted from its text, since the provider gives them only at the end.
/// </summary>
public sealed class AnthropicChatModel : IChatModel
{
    /// <summary>One more try on a failure that may pass, such as 429 or 529: the person is waiting for the answer.</summary>
    public const int Retries = 1;

    private readonly AnthropicClient _client;
    private readonly int _maxAnswerTokens;
    private readonly TimeSpan _timeout;

    public AnthropicChatModel(IOptions<ChatOptions> chat, IOptions<AnthropicChatOptions> anthropic)
        : this(chat, anthropic, null)
    {
    }

    /// <summary>With the HTTP client given, so the tests can send it to a fake answer instead of the API.</summary>
    public AnthropicChatModel(IOptions<ChatOptions> chat, IOptions<AnthropicChatOptions> anthropic, HttpClient? httpClient)
    {
        _maxAnswerTokens = chat.Value.MaxAnswerTokens;
        _timeout = chat.Value.Timeout;
        var settings = anthropic.Value;
        _client = httpClient is null
            ? new AnthropicClient { ApiKey = settings.ApiKey, BaseUrl = settings.Endpoint, Timeout = _timeout, MaxRetries = Retries }
            : new AnthropicClient { ApiKey = settings.ApiKey, BaseUrl = settings.Endpoint, Timeout = _timeout, MaxRetries = Retries, HttpClient = httpClient };
    }

    /// <summary>
    /// The tokens a stopped reply wrote, from its text (SPEC section 28): the provider counts them only in the last
    /// event of a stream, which a stopped one never reads. One for every three characters, rounded up, and no fewer
    /// than the first event counted; the thinking before the text isn't known, so it isn't in it.
    /// </summary>
    public static int StoppedOutputTokens(string text, int counted) => Math.Max(counted, (text.Length + 2) / 3);

    public async Task<ChatReply> AskAsync(ChatRequest request, CancellationToken ct)
    {
        Message answer;
        try
        {
            answer = await _client.Messages.Create(Parameters(request), cancellationToken: ct);
        }
        catch (Exception failure) when (AsFailure(failure, ct) is { } chatFailure)
        {
            throw chatFailure;
        }

        return AsReply(answer);
    }

    public async Task<ChatReply> StreamAsync(ChatRequest request, ChatListener listener, CancellationToken ct)
    {
        // The SDK reads the stream into the same Message a whole call gives, so the reply is read the same way. The
        // stop closes the call: the provider stops writing, and the reply is what came. The SDK's timeout holds only
        // until the stream begins, so the whole call is held to it here, as a whole one is.
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(ct, listener.Stop);
        ending.CancelAfter(_timeout);
        var whole = new MessageContentAggregator();
        var text = new StringBuilder();
        Message? started = null;
        try
        {
            await foreach (var streamed in _client.Messages.CreateStreaming(Parameters(request), ending.Token).CollectAsync(whole))
            {
                if (streamed.TryPickStart(out var start))
                {
                    started = start.Message;
                }
                else if (streamed.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var piece))
                {
                    text.Append(piece.Text);
                    await listener.Written(piece.Text);
                }
            }
        }
        catch (OperationCanceledException) when (listener.Stop.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return Stopped(request, started, text.ToString());
        }
        catch (Exception failure) when (AsFailure(failure, ct) is { } chatFailure)
        {
            throw chatFailure;
        }

        return AsReply(whole.Message());
    }

    // What the call cost is known from the first event: what was read, the prompt cache's apart. What was written comes
    // only at the end, so it's counted from the text; before the first event, nothing is known, and nothing is counted.
    private static ChatReply Stopped(ChatRequest request, Message? started, string text)
    {
        var usage = started?.Usage;
        return new ChatReply(
            ChatEnd.Stopped,
            text,
            [],
            started?.Model.Raw() ?? request.Model,
            checked((int)(usage?.InputTokens ?? 0)),
            StoppedOutputTokens(text, checked((int)(usage?.OutputTokens ?? 0))),
            CacheWriteTokens: checked((int)(usage?.CacheCreationInputTokens ?? 0)),
            CacheReadTokens: checked((int)(usage?.CacheReadInputTokens ?? 0)));
    }

    // Each failure as the person's wait needs it, the status alone: the exception inside may quote the request.
    private ChatFailedException? AsFailure(Exception failure, CancellationToken ct) => failure switch
    {
        // The status says enough: 401 for a wrong key, 404 for a wrong model, 429 for the rate limit, 529 when it's overloaded.
        AnthropicApiException refused => new($"The chat model refused the call with status {(int)refused.StatusCode}.", refused),
        AnthropicIOException or HttpRequestException => new("The chat model couldn't be reached.", failure),
        // An error event of a stream, such as overloaded_error: the reply had begun, so it isn't tried again.
        AnthropicSseException => new("The chat model failed in the middle of its reply.", failure),
        AnthropicException => new("The chat model answered something that isn't a reply.", failure),
        OperationCanceledException when !ct.IsCancellationRequested => new($"The chat model didn't answer in {_timeout}.", failure),
        _ => null,
    };

    private MessageCreateParams Parameters(ChatRequest request) =>
        new()
        {
            Model = request.Model,
            MaxTokens = _maxAnswerTokens,
            // The thinking is adaptive on these models unless turned off, and the effort says how much of it (SPEC
            // section 25.3): sent with every call, since the provider's default differs from one model to another.
            OutputConfig = new OutputConfig { Effort = request.Effort },
            // The API reads the tools first and the instructions next, the same in every call of every question that
            // day, so the mark at their end caches both (SPEC section 23.7). The history comes next, the same in every
            // round of a question and growing by one turn at the next question, with a mark of its own (section 26.7).
            // The question's messages come after it, unmarked: what the last round wrote into the cache no other call
            // would read.
            System = new List<TextBlockParam> { new() { Text = request.Instructions, CacheControl = new CacheControlEphemeral() } },
            Tools = [.. request.Tools.Select(AsTool)],
            Messages = [.. History(request.History), .. request.Messages.Select(AsMessage)],
        };

    private static ToolUnion AsTool(ChatTool tool) => new Tool
    {
        Name = tool.Name,
        Description = tool.Description,
        InputSchema = InputSchema.FromRawUnchecked(Members(tool.ParametersSchema)),
    };

    // Each earlier question as the person's turn and its answer as the model's, a text only: the API takes an earlier
    // answer without its thinking. The last answer ends with the history's mark.
    private static IEnumerable<MessageParam> History(IReadOnlyList<ChatTurn> history) =>
        history.SelectMany((turn, at) => new MessageParam[]
        {
            new UserMessageParam { Content = turn.Question },
            new AssistantMessageParam
            {
                Content = new List<ContentBlockParam>
                {
                    at == history.Count - 1
                        ? new TextBlockParam { Text = turn.Answer, CacheControl = new CacheControlEphemeral() }
                        : new TextBlockParam { Text = turn.Answer },
                },
            },
        });

    private static MessageParam AsMessage(ChatMessage message) => message switch
    {
        ChatMessage.FromPerson person => new UserMessageParam { Content = person.Text },
        ChatMessage.FromModel model => new AssistantMessageParam { Content = AsBlocks(model.Reply) },
        ChatMessage.ToolResults results => new UserMessageParam
        {
            Content = results.Results
                .Select(result => (ContentBlockParam)new ToolResultBlockParam { ToolUseID = result.CallId, Content = result.Content, IsError = result.Failed })
                .ToList(),
        },
        _ => throw new ChatFailedException($"The conversation has a message the chat model can't be sent: {message.GetType().Name}."),
    };

    // The reply as the API wrote it, block by block. A reply that didn't come from this model has only its text and its tool calls.
    private static List<ContentBlockParam> AsBlocks(ChatReply reply)
    {
        if (reply.ProviderContent is null)
        {
            List<ContentBlockParam> rebuilt = reply.Text.Length == 0 ? [] : [new TextBlockParam { Text = reply.Text }];
            rebuilt.AddRange(reply.ToolCalls.Select(call => (ContentBlockParam)new ToolUseBlockParam { ID = call.Id, Name = call.Name, Input = Members(call.Arguments) }));
            return rebuilt;
        }

        List<ContentBlockParam> blocks = [];
        foreach (var block in JsonNode.Parse(reply.ProviderContent)!.AsArray())
        {
            var type = block!["type"]!.GetValue<string>();
            blocks.Add(type switch
            {
                "text" => new TextBlockParam { Text = Text(block, "text") },
                "thinking" => new ThinkingBlockParam { Thinking = Text(block, "thinking"), Signature = Text(block, "signature") },
                "redacted_thinking" => new RedactedThinkingBlockParam { Data = Text(block, "data") },
                "tool_use" => new ToolUseBlockParam { ID = Text(block, "id"), Name = Text(block, "name"), Input = Members(block["input"]!.ToJsonString()) },
                _ => throw new ChatFailedException($"A reply kept a block the chat model can't be sent back: {type}."),
            });
        }

        return blocks;
    }

    private static ChatReply AsReply(Message answer)
    {
        var kept = new JsonArray();
        var text = new List<string>();
        var calls = new List<ChatToolCall>();
        foreach (var block in answer.Content)
        {
            if (block.TryPickText(out var written))
            {
                text.Add(written.Text);
                kept.Add(new JsonObject { ["type"] = "text", ["text"] = written.Text });
            }
            else if (block.TryPickThinking(out var thinking))
            {
                kept.Add(new JsonObject { ["type"] = "thinking", ["thinking"] = thinking.Thinking, ["signature"] = thinking.Signature });
            }
            else if (block.TryPickRedactedThinking(out var redacted))
            {
                kept.Add(new JsonObject { ["type"] = "redacted_thinking", ["data"] = redacted.Data });
            }
            else if (block.TryPickToolUse(out var toolUse))
            {
                var arguments = JsonSerializer.Serialize(toolUse.Input);
                calls.Add(new ChatToolCall(toolUse.ID, toolUse.Name, arguments));
                kept.Add(new JsonObject { ["type"] = "tool_use", ["id"] = toolUse.ID, ["name"] = toolUse.Name, ["input"] = JsonNode.Parse(arguments) });
            }
            else
            {
                throw new ChatFailedException("The chat model answered a block the application doesn't know.");
            }
        }

        var reason = answer.StopReason?.Raw();
        var end = reason switch
        {
            "end_turn" or "stop_sequence" => ChatEnd.Answered,
            "tool_use" => ChatEnd.AskedForTools,
            "max_tokens" => ChatEnd.CutShort,
            "refusal" => ChatEnd.Refused,
            _ => throw new ChatFailedException($"The chat model stopped for a reason the application doesn't know: {reason ?? "none"}."),
        };
        if ((end == ChatEnd.AskedForTools) != (calls.Count > 0))
        {
            throw new ChatFailedException($"The chat model stopped with {reason} and {calls.Count} tool calls.");
        }

        // The API's input_tokens are only those it neither wrote into the cache nor read from it, priced as input; those
        // two come apart, and may be missing when nothing was cached, as when the instructions are too short for it.
        return new ChatReply(
            end,
            string.Concat(text),
            calls,
            answer.Model.Raw(),
            checked((int)answer.Usage.InputTokens),
            checked((int)answer.Usage.OutputTokens),
            CacheWriteTokens: checked((int)(answer.Usage.CacheCreationInputTokens ?? 0)),
            CacheReadTokens: checked((int)(answer.Usage.CacheReadInputTokens ?? 0)),
            ProviderContent: kept.ToJsonString());
    }

    private static string Text(JsonNode block, string member) => block[member]?.GetValue<string>() ?? "";

    private static Dictionary<string, JsonElement> Members(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? [];
        }
        catch (JsonException failure)
        {
            throw new ChatFailedException("A tool's schema or arguments aren't a JSON object.", failure);
        }
    }
}
