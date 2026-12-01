using Kanabol.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Application.Features.Reports;

/// <summary>
/// The tasks finished in the interval (SPEC section 5.1.1), counted in the database by project and by
/// assignee; the moments are read to put them in their periods, which the interval's 366 days bound.
/// One reading for both who ask (SPEC section 21.1): the endpoint's handler, after ReportAccess, and the chat's
/// tool, so the page and the chat give the same numbers on the same filters. Who may read is the caller's to
/// check, and so is the interval: From and To are there, at most 366 days apart.
/// </summary>
public sealed class CompletedReport(IAppDbContext db)
{
    public async Task<CompletedReportDto> ReadAsync(IReportFilter filter, ReportGranularity granularity, CancellationToken ct)
    {
        var periods = ReportPeriods.Of(filter, granularity);
        var completed = db.CompletedIn(periods, filter).AsNoTracking();

        var moments = await completed.Select(task => task.CompletedAt!.Value).ToListAsync(ct);

        var byProject = await (
                from row in completed.GroupBy(task => task.ProjectId).Select(tasks => new { ProjectId = tasks.Key, Count = tasks.Count() })
                join project in db.Projects.IgnoreQueryFilters() on row.ProjectId equals project.Id
                orderby row.Count descending, project.Key
                select new ReportProjectCountDto(project.Id, project.Key, project.Name, row.Count))
            .ToListAsync(ct);

        var assignees = db.TaskAssignees.Where(assignee => completed.Any(task => task.Id == assignee.TaskId));
        if (filter.UserId is { } userId)
        {
            assignees = assignees.Where(assignee => assignee.UserId == userId);
        }

        // PostgreSQL runs ToUpper as upper(), which takes no culture to give: the names in any case.
#pragma warning disable CA1304, CA1311
        var byUser = await (
                from row in assignees.GroupBy(assignee => assignee.UserId).Select(rows => new { UserId = rows.Key, Count = rows.Count() })
                join user in db.Users on row.UserId equals user.Id
                orderby row.Count descending, user.DisplayName.ToUpper(), user.Id
                select new ReportUserCountDto(user.Id, user.DisplayName, row.Count))
            .ToListAsync(ct);
#pragma warning restore CA1304, CA1311

        var counts = periods.Count(moments);
        return new CompletedReportDto(
            moments.Count,
            byUser,
            byProject,
            [.. periods.Starts.Select((start, index) => new ReportPeriodCountDto(start, counts[index]))]);
    }
}
