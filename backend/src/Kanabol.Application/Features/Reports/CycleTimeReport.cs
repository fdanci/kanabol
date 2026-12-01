using Kanabol.Application.Abstractions;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Application.Features.Reports;

/// <summary>
/// Lead and cycle time of the tasks finished in the interval, and with a project the time in each of its
/// columns (SPEC section 5.1.1). EF gives no median: this reads each task's creation, completion and
/// ColumnId entries, and works out the averages and medians in memory, which the 366 days bound.
/// One reading for the endpoint's handler and the chat's tool (SPEC section 21.1), as CompletedReport is.
/// </summary>
public sealed class CycleTimeReport(IAppDbContext db)
{
    public async Task<CycleTimeReportDto> ReadAsync(IReportFilter filter, CancellationToken ct)
    {
        var periods = ReportPeriods.Of(filter);
        var timelines = await db.CompletedIn(periods, filter)
            .AsNoTracking()
            .Select(task => new FinishedTaskTimeline(
                task.ProjectId,
                task.ColumnId,
                task.CreatedAt,
                task.CompletedAt!.Value,
                db.TaskHistoryEntries
                    .Where(entry => entry.TaskId == task.Id && entry.Field == TaskHistoryFields.ColumnId)
                    .OrderBy(entry => entry.ChangedAt)
                    .ThenBy(entry => entry.Id)
                    .Select(entry => new ColumnMove(entry.OldValue, entry.NewValue, entry.ChangedAt))
                    .ToList()))
            .ToListAsync(ct);

        // Each project's În lucru, where the cycle starts.
        var projectIds = timelines.Select(timeline => timeline.ProjectId).Distinct().ToList();
        var inProgress = await db.BoardColumns
            .Where(column => projectIds.Contains(column.ProjectId) && column.Kind == ColumnKind.InProgress)
            .ToDictionaryAsync(column => column.ProjectId, column => column.Id, ct);

        return new CycleTimeReportDto(
            timelines.Count,
            ReportDurations.Of([.. timelines.Select(timeline => timeline.LeadTime)]),
            ReportDurations.Of([.. timelines.Select(timeline => timeline.CycleTime(inProgress.GetValueOrDefault(timeline.ProjectId)))]),
            filter.ProjectId is { } projectId ? await PerColumn(projectId, timelines, ct) : null);
    }

    /// <summary>The project's columns from the left, each with the stays of the tasks that were in it; a column deleted since isn't there.</summary>
    private async Task<List<ReportColumnDurationDto>> PerColumn(Guid projectId, List<FinishedTaskTimeline> timelines, CancellationToken ct)
    {
        var columns = await db.BoardColumns
            .Where(column => column.ProjectId == projectId)
            .OrderBy(column => column.Position)
            .Select(column => new { column.Id, column.Name })
            .ToListAsync(ct);
        var stays = timelines.Select(timeline => timeline.Stays()).ToList();

        return
        [
            .. columns.Select(column =>
            {
                var durations = ReportDurations.Of([.. stays.Where(task => task.ContainsKey(column.Id)).Select(task => task[column.Id])]);
                return new ReportColumnDurationDto(column.Id, column.Name, durations.AverageSeconds, durations.MedianSeconds);
            }),
        ];
    }
}
