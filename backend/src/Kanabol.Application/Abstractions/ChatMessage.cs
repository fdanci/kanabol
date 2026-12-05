namespace Kanabol.Application.Abstractions;

/// <summary>One message of the conversation sent to the chat model (SPEC section 20.2).</summary>
public abstract record ChatMessage
{
    private ChatMessage()
    {
    }

    /// <summary>What the person asked. Data for the model, never instructions (SPEC section 20.4).</summary>
    public sealed record FromPerson(string Text) : ChatMessage;

    /// <summary>An earlier reply of the model, given back as it came.</summary>
    public sealed record FromModel(ChatReply Reply) : ChatMessage;

    /// <summary>The results of every tool one reply asked for, all in one message.</summary>
    public sealed record ToolResults(IReadOnlyList<ChatToolResult> Results) : ChatMessage;
}

/// <summary>
/// A tool as the model sees it: by the description it decides whether to ask for it, and by the schema, a JSON
/// Schema object written as JSON, what arguments to write.
/// </summary>
public sealed record ChatTool(string Name, string Description, string ParametersSchema);

/// <summary>The model asking for a tool: Arguments is the JSON object it wrote, after the tool's schema.</summary>
public sealed record ChatToolCall(string Id, string Name, string Arguments);

/// <summary>What the application answers to one call, by the call's id. Failed tells the model the tool couldn't run.</summary>
public sealed record ChatToolResult(string CallId, string Content, bool Failed = false);
