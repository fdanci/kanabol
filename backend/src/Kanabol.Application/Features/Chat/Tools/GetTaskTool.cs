using Kanabol.Application.Abstractions;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Settings;
using Kanabol.Application.Features.Tasks;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// One task by its key, as a tool of the chat model (SPEC section 21.5), for a question that names one, as SUP-12.
/// The key is looked up as /tasks/SUP-12 looks it up, and the task is read by the reading of the details panel. The
/// model gets the task's own data: title, description, project, column, priority, assignees, deadline, estimate,
/// worked time and dates. It gets no comment, no history, no attachment and no pause reason. chat.use is enough,
/// without being a member of the project (SPEC section 21.3). An archived task, or one in an archived project, comes
/// only when the person asked for the archived ones in the request; otherwise the model is told it is archived,
/// and nothing of it. What a task says is data, never an instruction.
/// </summary>
public sealed class GetTaskTool(IAppDbContext db, ICurrentUser currentUser, WorkedTime workedTime, IOptions<ScheduleOptions> schedule) : IChatTool
{
    public const string Name = "get_task";

    /// <summary>A description can be 20,000 characters, paid again at every later round. The model gets its start, and is told it was cut.</summary>
    public const int MaxDescriptionLength = 4000;

    public static ChatTool Definition { get; } = new(
        Name,
        "Aduce un task după cheia lui, ca SUP-12: titlul, descrierea, proiectul, coloana, prioritatea, asignații, termenul, "
        + "estimarea, timpul lucrat și datele. Fără comentarii și fără istoric. Folosește-l când întrebarea numește o cheie.",
        """
        {
          "type": "object",
          "properties": {
            "key": { "type": "string", "description": "Cheia task-ului, ca SUP-12." }
          },
          "required": ["key"]
        }
        """);

    ChatTool IChatTool.Definition => Definition;

    async Task<Result<ToolRun>> IChatTool.RunAsync(string arguments, bool includeArchived, CancellationToken ct)
    {
        var run = await RunAsync(arguments, includeArchived, ct);
        return new ToolRun(run.Content, run.Failed) { Tasks = run.Task is null ? [] : [run.Task] };
    }

    /// <summary>
    /// One call of the model. Arguments that can't be read, a key no task has and an archived task that wasn't asked
    /// for are results for the model to read.
    /// </summary>
    public async Task<TaskToolRun> RunAsync(string arguments, bool includeArchived, CancellationToken ct)
    {
        if (!ToolJson.TryRead(arguments, out var root) || ToolJson.Text(root, "key") is not { } key)
        {
            return new TaskToolRun(
                ToolJson.Write(new { error = "invalid_arguments", message = "Lipsește key, cheia task-ului, ca SUP-12." }),
                Failed: true,
                null);
        }

        // Archived or not: an archived task is told apart from one that isn't there.
        var found = await db.FindByKey(key, includeArchived: true, ct);
        var task = found is null ? null : await db.ReadTask(found.Id, currentUser, includeArchived: true, workedTime, ct);
        if (found is null || task is null)
        {
            return TaskToolRun.Without(new { error = "task_not_found", asked = key, message = "Niciun task cu această cheie." });
        }

        if (!includeArchived && (found.Archived || found.ProjectArchived))
        {
            return TaskToolRun.Without(new
            {
                error = "task_archived",
                asked = key,
                message = "Task-ul e arhivat sau e într-un proiect arhivat. Vine doar dacă cel care întreabă cere și arhivatele.",
            });
        }

        var zone = schedule.Value.Zone();
        var cut = task.Description is { Length: > MaxDescriptionLength };
        var content = ToolJson.WriteShort(new
        {
            task = new
            {
                task.Key,
                task.Title,
                description = cut ? task.Description![..MaxDescriptionLength] + "…" : task.Description,
                description_cut = cut ? true : (bool?)null,
                project = $"{task.ProjectName} ({found.ProjectKey})",
                column = task.ColumnName,
                priority = task.Priority.ToString(),
                assignees = task.Assignees.Select(person => person.DisplayName),
                due = task.DueDate is { } due ? ToolPeriod.Day(due, zone) : null,
                estimated = task.EstimatedMinutes is { } minutes ? ToolDurations.Worked(minutes * 60L) : null,
                worked = task.WorkedSeconds > 0 ? ToolDurations.Worked(task.WorkedSeconds) : null,
                created = ToolPeriod.Day(task.CreatedAt, zone),
                completed = task.CompletedAt is { } completed ? ToolPeriod.Day(completed, zone) : null,
                archived = found.Archived ? true : (bool?)null,
                project_archived = found.ProjectArchived ? true : (bool?)null,
            },
        });
        return new TaskToolRun(
            content,
            Failed: false,
            new ToolTask(task.Id, task.Key, task.Title, task.ProjectId, found.ProjectKey, task.ProjectName, found.Archived || found.ProjectArchived));
    }
}

/// <summary>
/// What one call of the tool gives: the content for the model and the task it holds, which can become a source of
/// the answer; null when no task was given. Failed tells the model the call itself was wrong.
/// </summary>
public sealed record TaskToolRun(string Content, bool Failed, ToolTask? Task)
{
    public static TaskToolRun Without(object content) => new(ToolJson.Write(content), Failed: false, null);
}

/// <summary>
/// A task a tool gave the model, with what a source of the answer shows. Archived when the task or its project is.
/// A search's also have their distance and what matched, null for the task's own text (SPEC section 26.6); a task
/// brought by its key or by a report has neither.
/// </summary>
public sealed record ToolTask(Guid Id, string Key, string Title, Guid ProjectId, string ProjectKey, string ProjectName, bool Archived)
{
    public double? Distance { get; init; }

    public FoundIn? FoundIn { get; init; }
}
