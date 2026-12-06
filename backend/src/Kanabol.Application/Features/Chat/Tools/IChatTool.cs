using Kanabol.Application.Abstractions;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Reports;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// A tool the chat model may ask for (SPEC sections 20.2 and 21.1). The loop knows the tools only through this: it
/// offers the model each one's definition, picks the one a call names and sends its result back. What a tool does
/// is the tool's own. IncludeArchived is the person's choice in the request, never an argument of the model; a
/// tool it doesn't concern leaves it aside. A failure stops the whole answer; anything the model can put right, or
/// has to be told, is a result.
/// </summary>
public interface IChatTool
{
    ChatTool Definition { get; }

    Task<Result<ToolRun>> RunAsync(string arguments, bool includeArchived, CancellationToken ct);
}

/// <summary>
/// What one call of a tool gives the loop: the content for the model, and whether the call itself was wrong, so the
/// model can write it again. Beside them, what the application keeps for the answer: the tasks the content holds,
/// which alone can become sources, and the tokens, their cost and the filters of a search.
/// </summary>
public sealed record ToolRun(string Content, bool Failed)
{
    /// <summary>Found by a search, brought by its key, or listed as over its estimate: any of them the answer may name.</summary>
    public IReadOnlyList<ToolTask> Tasks { get; init; } = [];

    /// <summary>The tokens the embedding model used for a search's text; nothing for the other tools.</summary>
    public int SearchTokens { get; init; }

    /// <summary>What those tokens cost, in dollars, as written on the search's call (SPEC section 23.2).</summary>
    public decimal SearchCostUsd { get; init; }

    /// <summary>The filters a search ran with, null for a call that searched nothing.</summary>
    public SearchFilters? Search { get; init; }

    /// <summary>The figures a call gave and the filters they are of, null for a call that gave none.</summary>
    public FigureFilters? Figures { get; init; }
}

/// <summary>
/// The figures one call gave, in the words the answer shows (SPEC section 21.6). Kind is the report, as the model
/// names it (completed, cycle_time, deadlines, work_time), tasks_now for the count of the tasks as they are,
/// which has no period, or duration for a task's estimate (section 27.5). The days are both included. By is the
/// step of the series, null when there was none.
/// </summary>
public sealed record FigureFilters(string Kind, string? Project, string? Person, DateOnly? From, DateOnly? To, ReportGranularity? By)
{
    public const string TasksNow = "tasks_now";

    public const string Duration = "duration";

    /// <summary>The key of the task a duration is of; null for one the model described, and for the other kinds.</summary>
    public string? Task { get; init; }

    /// <summary>The task the model described, for a duration of one not created yet; null otherwise.</summary>
    public string? Text { get; init; }

    /// <summary>How many similar finished tasks a duration is of; null for the other kinds.</summary>
    public int? Similar { get; init; }
}
