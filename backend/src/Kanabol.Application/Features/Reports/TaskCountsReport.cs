using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Tasks;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Application.Features.Reports;

/// <summary>
/// The tasks as they are now (SPEC section 21.4), which none of the four reports gives: they count what was finished
/// in an interval. Counted in the database by project and by column: an open task is one that isn't finished, in any
/// column but Gata, and a done one is in Gata and still on the board. Archived tasks aren't counted, nor the tasks
/// of an archived project, which has nothing in progress, as the overdue tasks of the deadlines report have it.
/// With a person, only the tasks assigned to them. Read by the chat's tool; who may read is the caller's to check.
/// </summary>
public sealed class TaskCountsReport(IAppDbContext db)
{
    public async Task<TaskCountsDto> ReadAsync(Guid? projectId, Guid? userId, CancellationToken ct)
    {
        // The project filter is written out, since Tasks turns the global query filters off.
        var tasks = db.Tasks(includeArchived: false).Where(task =>
            db.Projects.IgnoreQueryFilters().Any(project => project.Id == task.ProjectId && project.ArchivedAt == null));
        if (projectId is { } onlyProject)
        {
            tasks = tasks.Where(task => task.ProjectId == onlyProject);
        }

        if (userId is { } onlyUser)
        {
            tasks = tasks.Where(task => db.TaskAssignees.Any(assignee => assignee.TaskId == task.Id && assignee.UserId == onlyUser));
        }

        var byColumn = await tasks
            .GroupBy(task => new { task.ProjectId, task.ColumnId })
            .Select(rows => new { rows.Key.ProjectId, rows.Key.ColumnId, Count = rows.Count() })
            .ToListAsync(ct);
        var byPriority = await tasks
            .Where(task => task.CompletedAt == null)
            .GroupBy(task => task.Priority)
            .Select(rows => new { Priority = rows.Key, Count = rows.Count() })
            .ToListAsync(ct);

        // The projects that have something counted, and the one asked for, which is listed also when it has nothing.
        var projectIds = byColumn.Select(row => row.ProjectId).Append(projectId ?? Guid.Empty).Distinct().ToList();
        var projects = await db.Projects
            .Where(project => projectIds.Contains(project.Id))
            .Select(project => new { project.Id, project.Key, project.Name })
            .ToListAsync(ct);
        var columns = await db.BoardColumns
            .Where(column => projectIds.Contains(column.ProjectId))
            .OrderBy(column => column.Position)
            .Select(column => new { column.Id, column.ProjectId, column.Name, column.Kind })
            .ToListAsync(ct);

        var counts = byColumn.ToDictionary(row => row.ColumnId, row => row.Count);
        var byProject = projects
            .Select(project =>
            {
                var own = columns
                    .Where(column => column.ProjectId == project.Id)
                    .Select(column => new ColumnTaskCountDto(column.Name, column.Kind, counts.GetValueOrDefault(column.Id)))
                    .ToList();
                return new ProjectTaskCountsDto(
                    project.Id,
                    project.Key,
                    project.Name,
                    own.Where(column => column.Kind != ColumnKind.Done).Sum(column => column.Count),
                    own.Where(column => column.Kind == ColumnKind.Done).Sum(column => column.Count),
                    own);
            })
            .OrderByDescending(project => project.Open)
            .ThenBy(project => project.Key, StringComparer.Ordinal)
            .ToList();

        return new TaskCountsDto(
            byProject.Sum(project => project.Open),
            byProject.Sum(project => project.Done),
            [.. byPriority.OrderByDescending(row => row.Priority).Select(row => new PriorityTaskCountDto(row.Priority, row.Count))],
            byProject);
    }
}

/// <summary>
/// The tasks of now: Open those not finished, Done those in Gata, both without the archived ones. OpenByPriority
/// has the open ones, from the highest priority, and only the priorities that have any. ByProject has the projects
/// with something counted, the ones with most open tasks first.
/// </summary>
public sealed record TaskCountsDto(
    int Open,
    int Done,
    IReadOnlyList<PriorityTaskCountDto> OpenByPriority,
    IReadOnlyList<ProjectTaskCountsDto> ByProject);

/// <summary>A project's tasks of now, and how many are in each of its columns, in the board's order.</summary>
public sealed record ProjectTaskCountsDto(Guid ProjectId, string Key, string Name, int Open, int Done, IReadOnlyList<ColumnTaskCountDto> Columns);

public sealed record ColumnTaskCountDto(string Name, ColumnKind Kind, int Count);

public sealed record PriorityTaskCountDto(TaskPriority Priority, int Count);
