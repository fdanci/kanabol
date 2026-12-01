using Kanabol.Application.Abstractions;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Reports;
using Kanabol.Application.Features.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// The reports as a tool of the chat model (SPEC section 21.1): one tool, with the report as an argument, because
/// the project, the person and the period are the same for all of them and their descriptions are paid at every
/// call. The model asks, and this code runs the reading the Reports page runs, so both give the same numbers on the
/// same filters; the model never counts and never writes SQL. The project and the person come by name, and one
/// that isn't found goes back as not found, with nothing counted. Without a period it takes the last 30 days,
/// today included, as the page opens, and the result always says the period it used. The figures are the reports':
/// tasks archived after they were finished and those of archived projects are counted, so an archived project
/// can be named too, whatever the request says about archived tasks. Durations and shares go in words, rounded
/// as the page rounds them (ToolDurations). The result stays short, because it is paid again at every later round
/// (SPEC section 21.8): the series comes only when asked for, a series of more than 26 weeks is stepped by months,
/// a list has 20 rows at most, and what isn't there isn't written.
/// </summary>
public sealed class ReportTool(
    IAppDbContext db,
    ToolNames names,
    CompletedReport completed,
    CycleTimeReport cycleTime,
    DeadlinesReport deadlines,
    WorkTimeReport workTime,
    IOptions<ScheduleOptions> schedule,
    IClock clock) : IChatTool
{
    public const string Name = "get_report";

    /// <summary>The days a report covers when the question gives no period, as the Reports page opens.</summary>
    public const int DefaultDays = 30;

    /// <summary>Half a year of weeks. A longer period asked by the week is stepped by months, 13 of them at most.</summary>
    public const int MaxWeeks = 26;

    /// <summary>The rows of a list by person or by project, the first ones in the report's order; the result says how many are left out.</summary>
    public const int MaxRows = 20;

    public static ChatTool Definition { get; } = new(
        Name,
        "Întoarce cifrele unui raport, pe o perioadă. Sunt cifrele de pe pagina Rapoarte. "
        + "completed: câte task-uri s-au terminat în perioadă, în total, pe om și pe proiect. "
        + "cycle_time: cât au durat task-urile terminate în perioadă, de la creare (lead time) și de la intrarea în lucru (cycle time), "
        + "ca medie și mediană; cu un proiect, și timpul petrecut pe fiecare coloană. "
        + "deadlines: câte task-uri au acum termenul depășit, oricare ar fi perioada, și câte s-au terminat în perioadă după termen "
        + "și câte la timp. "
        + "work_time: timpul lucrat față de cel estimat la task-urile terminate în perioadă, în orele programului de lucru: abaterea, "
        + "pe om, pe proiect, și task-urile care au depășit estimarea. "
        + "Un task cu mai mulți asignați se numără la fiecare dintre ei, deci suma pe oameni poate depăși totalul.",
        """
        {
          "type": "object",
          "properties": {
            "report": { "type": "string", "enum": ["completed", "cycle_time", "deadlines", "work_time"], "description": "Raportul cerut." },
            "project": { "type": "string", "description": "Proiectul, după cheie sau nume. Doar dacă întrebarea numește un proiect." },
            "person": { "type": "string", "description": "Numele omului. Doar dacă întrebarea numește un om." },
            "from": { "type": "string", "description": "Prima zi a perioadei, ca AAAA-LL-ZZ. Fără perioadă se iau ultimele 30 de zile." },
            "to": { "type": "string", "description": "Ultima zi a perioadei, inclusă, ca AAAA-LL-ZZ." },
            "by": { "type": "string", "enum": ["week", "month"], "description": "Doar la completed și deadlines, și doar dacă întrebarea cere evoluția în timp: cifrele și pe săptămâni sau pe luni. Fără el nu vine nicio serie." }
          },
          "required": ["report"]
        }
        """);

    /// <summary>
    /// One call of the model. Arguments that can't be read, a period the reports don't take and a name that isn't
    /// found are all results for the model to read, never a failure of the question.
    /// </summary>
    public async Task<ReportToolRun> RunAsync(string arguments, CancellationToken ct)
    {
        if (!Arguments.TryRead(arguments, out var asked, out var problem))
        {
            return ReportToolRun.Unreadable(problem);
        }

        var zone = schedule.Value.Zone();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, zone).DateTime);
        var period = asked.Period.Whole(today, DefaultDays);
        var (start, end) = (period.Start(zone)!.Value, period.End(zone)!.Value);
        if (end - start > TimeSpan.FromDays(ReportRuleExtensions.MaxDays))
        {
            return ReportToolRun.Unreadable($"Perioada are cel mult {ReportRuleExtensions.MaxDays} de zile.");
        }

        // The reports count archived projects too, so one of them can be named, whatever the request says.
        var named = await names.FindAsync(asked.Project, asked.Person, includeArchived: true, "Nu s-a calculat nimic.", ct);
        if (named.NotFound is { } notFound)
        {
            return new ReportToolRun(notFound, Failed: false, null);
        }

        var filter = new Filter(start, end, named.Project?.Id, named.Person?.Id);
        // The step of the series: none unless asked for, and months for a period too long for weeks.
        var days = period.To!.Value.DayNumber - period.From!.Value.DayNumber + 1;
        var tooLongForWeeks = asked.By == ReportGranularity.Week && days > MaxWeeks * 7;
        var by = asked.Report is ReportKind.Completed or ReportKind.Deadlines
            ? tooLongForWeeks ? ReportGranularity.Month : asked.By
            : null;
        var step = by is null ? null : new Step(by.Value, tooLongForWeeks ? $"Perioada are peste {MaxWeeks} de săptămâni: seria e pe luni." : null);
        var filters = new ReportFilters(Written(asked.Report), named.Project?.Label, named.Person?.Name, period.From.Value, period.To.Value, by);
        IReadOnlyList<ToolTask> tasks = [];
        object figures;
        switch (asked.Report)
        {
            case ReportKind.Completed:
                figures = Completed(await completed.ReadAsync(filter, by ?? ReportGranularity.Week, ct), step);
                break;
            case ReportKind.CycleTime:
                figures = CycleTime(await cycleTime.ReadAsync(filter, ct));
                break;
            case ReportKind.Deadlines:
                figures = Deadlines(await deadlines.ReadAsync(filter, by ?? ReportGranularity.Week, ct), step);
                break;
            default:
                var worked = await workTime.ReadAsync(filter, ct);
                figures = WorkTime(worked);
                tasks = await Named(worked.Over, ct);
                break;
        }
        var content = ToolJson.Write(
            new
            {
                report = filters.Report,
                period = new
                {
                    from = ToolPeriod.Written(filters.From),
                    to = ToolPeriod.Written(filters.To),
                    note = PeriodNote(asked.Period),
                },
                project = filters.Project,
                person = filters.Person,
            },
            figures);
        return new ReportToolRun(content, Failed: false, filters) { Tasks = tasks };
    }

    /// <summary>
    /// The tasks over their estimate, which the model gets by key and title, with what a source of the answer
    /// shows: the answer may name one of them, and then it leans on it (SPEC section 21.6).
    /// </summary>
    private async Task<IReadOnlyList<ToolTask>> Named(IReadOnlyList<ReportOverrunDto> over, CancellationToken ct)
    {
        if (over.Count == 0)
        {
            return [];
        }

        var ids = over.Select(row => row.TaskId).ToList();
        var where = await (
                from task in db.TaskItems.IgnoreQueryFilters()
                join project in db.Projects.IgnoreQueryFilters() on task.ProjectId equals project.Id
                where ids.Contains(task.Id)
                select new { task.Id, task.ProjectId, ProjectKey = project.Key, ProjectName = project.Name, Archived = task.ArchivedAt != null || project.ArchivedAt != null })
            .ToDictionaryAsync(row => row.Id, ct);
        return [.. over.Select(row => new ToolTask(row.TaskId, row.Key, row.Title, where[row.TaskId].ProjectId, where[row.TaskId].ProjectKey, where[row.TaskId].ProjectName, where[row.TaskId].Archived))];
    }

    ChatTool IChatTool.Definition => Definition;

    /// <summary>The figures are the reports', whatever the request says about archived tasks.</summary>
    async Task<Result<ToolRun>> IChatTool.RunAsync(string arguments, bool includeArchived, CancellationToken ct)
    {
        var run = await RunAsync(arguments, ct);
        return new ToolRun(run.Content, run.Failed)
        {
            Tasks = run.Tasks,
            Figures = run.Filters is { } ran ? new FigureFilters(ran.Report, ran.Project, ran.Person, ran.From, ran.To, ran.By) : null,
        };
    }

    private static object Completed(CompletedReportDto report, Step? step) => new
    {
        report.Total,
        by_person = report.ByUser.Take(MaxRows).Select(row => new { row.Name, row.Count }),
        people_not_listed = NotListed(report.ByUser.Count),
        by_project = report.ByProject.Take(MaxRows).Select(row => new { project = Project(row.Name, row.Key), row.Count }),
        projects_not_listed = NotListed(report.ByProject.Count),
        series = step is null
            ? null
            : new
            {
                by = Written(step.By),
                step.Note,
                // Each period by the day it starts on, with its count: half the length of a list of objects.
                periods = report.Series.ToDictionary(row => PeriodDay(row.PeriodStart), row => row.Count),
            },
    };

    private static object CycleTime(CycleTimeReportDto report) => new
    {
        finished_tasks = report.Count,
        lead_time = Duration(report.LeadTime.AverageSeconds, report.LeadTime.MedianSeconds),
        cycle_time = Duration(report.CycleTime.AverageSeconds, report.CycleTime.MedianSeconds),
        per_column = report.PerColumn?.Select(row => new
        {
            column = row.Name,
            average = ToolDurations.Elapsed(row.AverageSeconds),
            median = ToolDurations.Elapsed(row.MedianSeconds),
        }),
    };

    private static object Deadlines(DeadlinesReportDto report, Step? step) => new
    {
        overdue_now = report.Overdue,
        report.CompletedLate,
        report.CompletedOnTime,
        on_time_rate = ToolDurations.Share(report.OnTimeRate),
        series = step is null
            ? null
            : new
            {
                by = Written(step.By),
                step.Note,
                periods = report.Series.ToDictionary(row => PeriodDay(row.PeriodStart), row => new { row.OnTime, row.Late }),
            },
    };

    private static object WorkTime(WorkTimeReportDto report) => new
    {
        finished_tasks = report.Count,
        with_estimate_and_work = report.EstimatedCount,
        estimated = ToolDurations.Worked(report.EstimatedSeconds),
        worked = ToolDurations.Worked(report.WorkedSeconds),
        deviation = ToolDurations.Deviation(report.EstimatedSeconds, report.WorkedSeconds),
        over_estimate = report.OverCount,
        by_person = report.ByUser.Take(MaxRows).Select(row => new
        {
            row.Name,
            row.Count,
            estimated = ToolDurations.Worked(row.EstimatedSeconds),
            worked = ToolDurations.Worked(row.WorkedSeconds),
            deviation = ToolDurations.Deviation(row.EstimatedSeconds, row.WorkedSeconds),
        }),
        people_not_listed = NotListed(report.ByUser.Count),
        by_project = report.ByProject.Take(MaxRows).Select(row => new
        {
            project = Project(row.Name, row.Key),
            row.Count,
            estimated = ToolDurations.Worked(row.EstimatedSeconds),
            worked = ToolDurations.Worked(row.WorkedSeconds),
            deviation = ToolDurations.Deviation(row.EstimatedSeconds, row.WorkedSeconds),
        }),
        projects_not_listed = NotListed(report.ByProject.Count),
        over = report.Over.Select(row => new
        {
            row.Key,
            row.Title,
            estimated = ToolDurations.Worked(row.EstimatedSeconds),
            worked = ToolDurations.Worked(row.WorkedSeconds),
        }),
    };

    private static object Duration(long? averageSeconds, long? medianSeconds) =>
        new { average = ToolDurations.Elapsed(averageSeconds), median = ToolDurations.Elapsed(medianSeconds) };

    private static string Project(string name, string key) => $"{name} ({key})";

    /// <summary>How many rows a list leaves out, or nothing when it has them all.</summary>
    private static int? NotListed(int rows) => rows > MaxRows ? rows - MaxRows : null;

    /// <summary>
    /// The day on the clock the period started with: past a change of the clock a start is an hour off
    /// (ReportPeriods), and the day in the zone would be the one before.
    /// </summary>
    private static string PeriodDay(DateTimeOffset start) => ToolPeriod.Written(DateOnly.FromDateTime(start.DateTime));

    /// <summary>What the application filled in, so the answer can say the period wasn't the question's.</summary>
    private static string? PeriodNote(ToolPeriod asked) => (asked.From, asked.To) switch
    {
        (null, null) => $"Cererea n-a dat o perioadă: s-au luat ultimele {DefaultDays} de zile, cu azi.",
        (not null, null) => "Cererea n-a dat ultima zi: perioada ține până azi.",
        (null, not null) => $"Cererea n-a dat prima zi: s-au luat cele {DefaultDays} de zile de până la ultima.",
        _ => null,
    };

    private static string Written(ReportGranularity by) => by == ReportGranularity.Month ? "month" : "week";

    private static string Written(ReportKind report) => report switch
    {
        ReportKind.Completed => "completed",
        ReportKind.CycleTime => "cycle_time",
        ReportKind.Deadlines => "deadlines",
        _ => "work_time",
    };

    private enum ReportKind
    {
        Completed,
        CycleTime,
        Deadlines,
        WorkTime,
    }

    /// <summary>The step a series is given by, with what the application changed about it, when it did.</summary>
    private sealed record Step(ReportGranularity By, string? Note);

    /// <summary>What the readings take: the instants of the period and the ids the names came to.</summary>
    private sealed record Filter(DateTimeOffset? From, DateTimeOffset? To, Guid? ProjectId, Guid? UserId) : IReportFilter;

    private sealed record Arguments(ReportKind Report, string? Project, string? Person, ToolPeriod Period, ReportGranularity? By)
    {
        public static bool TryRead(string json, out Arguments arguments, out string problem)
        {
            arguments = null!;
            if (!ToolJson.TryRead(json, out var root))
            {
                problem = "Argumentele nu sunt JSON.";
                return false;
            }

            ReportKind? report = ToolJson.Text(root, "report") switch
            {
                "completed" => ReportKind.Completed,
                "cycle_time" => ReportKind.CycleTime,
                "deadlines" => ReportKind.Deadlines,
                "work_time" => ReportKind.WorkTime,
                _ => null,
            };
            if (report is not { } kind)
            {
                problem = "report e completed, cycle_time, deadlines sau work_time.";
                return false;
            }

            if (!ToolPeriod.TryRead(root, out var period, out problem))
            {
                return false;
            }

            ReportGranularity? by = null;
            if (ToolJson.Text(root, "by") is { } step)
            {
                if (step is not ("week" or "month"))
                {
                    problem = "by e week sau month.";
                    return false;
                }

                by = step == "month" ? ReportGranularity.Month : ReportGranularity.Week;
            }

            arguments = new Arguments(kind, ToolJson.Text(root, "project"), ToolJson.Text(root, "person"), period, by);
            return true;
        }
    }
}

/// <summary>
/// What one call of the tool gives: the content for the model and the filters the report ran with, null when it
/// didn't run. Failed tells the model the call itself was wrong, so it can write it again.
/// </summary>
public sealed record ReportToolRun(string Content, bool Failed, ReportFilters? Filters)
{
    /// <summary>The tasks the content names, which can become sources of the answer: those over their estimate, for the worked time.</summary>
    public IReadOnlyList<ToolTask> Tasks { get; init; } = [];

    public static ReportToolRun Unreadable(string problem) =>
        new(ToolJson.Write(new { error = "invalid_arguments", message = problem }), Failed: true, null);
}

/// <summary>
/// The filters one report ran with, in the words the answer shows: names and days, both included. By is the step
/// the series was given by, null when the result has no series.
/// </summary>
public sealed record ReportFilters(string Report, string? Project, string? Person, DateOnly From, DateOnly To, ReportGranularity? By);
