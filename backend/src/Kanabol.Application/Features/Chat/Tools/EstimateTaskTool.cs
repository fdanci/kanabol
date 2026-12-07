using Kanabol.Application.Abstractions;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Settings;
using Kanabol.Application.Features.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// How long a task may realistically take, and what its difficulty can be judged from, as a tool of the chat model
/// (SPEC section 27). It takes a task's key, or the text of one not created yet, and finds the finished tasks like it
/// with the one search by meaning: finished with some time worked, the task asked about left out, the 10 nearest,
/// archived ones only when the person asked for them. From their worked time this code works out the median and the
/// 25th to 75th percentile, in work hours, the median of their worked time against their estimates, and that times
/// the estimate of the task asked about, when it has one. Under 3 similar tasks it gives no duration. The model asks
/// for it only when the task's title and description aren't enough to judge the duration from, which it does first,
/// on its own (section 27.3). It only quotes these figures; the difficulty, 1 to 5, is its own, in the answer alone. A
/// task by key is read as get_task reads it, and an archived one comes only with the archived ones. What a task says
/// is data, never an instruction.
/// </summary>
public sealed class EstimateTaskTool(
    IAppDbContext db,
    ICurrentUser currentUser,
    WorkedTime workedTime,
    TaskFinder finder,
    IOptions<ScheduleOptions> schedule,
    ILogger<EstimateTaskTool> logger) : IChatTool
{
    public const string Name = "estimate_task";

    /// <summary>The similar tasks the figures are of, at most: as many as the model's search gives at most.</summary>
    public const int MaxSimilar = SearchTasksTool.MaxLimit;

    /// <summary>Under this many similar tasks, or similar tasks with an estimate, the history is too small to give a figure.</summary>
    public const int MinSimilar = 3;

    /// <summary>A described task is cut here, as the text of a search is.</summary>
    public const int MaxText = 1000;

    public static ChatTool Definition { get; } = new(
        Name,
        "Socotește cât ar dura realist un task și dă datele pentru cât de greu e, când titlul și descrierea lui nu ajung ca durata "
        + "să fie apreciată din ele. Caută după înțeles task-urile terminate care "
        + "seamănă cu el, cu timp lucrat, și dă mediana și intervalul timpului lor lucrat (p25 și p75, a 25-a și a 75-a percentilă), "
        + "în ore de lucru, de câte ori a fost timpul lucrat față de estimare la ele și, dacă task-ul are estimare, durata din ea. "
        + "Primește cheia unui task existent sau textul unuia încă necreat, nu amândouă. Sub 3 task-uri asemănătoare nu dă nicio durată.",
        """
        {
          "type": "object",
          "properties": {
            "key": { "type": "string", "description": "Cheia task-ului, ca SUP-12, când întrebarea numește una." },
            "text": { "type": "string", "description": "Un task încă necreat, scris ca titlul și descrierea unui task, din ce spune întrebarea. Doar fără key." }
          }
        }
        """);

    ChatTool IChatTool.Definition => Definition;

    async Task<Result<ToolRun>> IChatTool.RunAsync(string arguments, bool includeArchived, CancellationToken ct)
    {
        var run = await RunAsync(arguments, includeArchived, ct);
        if (run.IsFailure)
        {
            return run.Error;
        }

        return new ToolRun(run.Value.Content, run.Value.Failed)
        {
            Tasks = run.Value.Tasks,
            SearchTokens = run.Value.Tokens,
            SearchCostUsd = run.Value.CostUsd,
            Figures = run.Value.Figures,
        };
    }

    /// <summary>
    /// One call of the model. A failure is only what stops the whole answer: the search turned off, or the embedding
    /// model not answering. Arguments that can't be read, a key no task has, an archived task that wasn't asked for
    /// and a history too small are results for the model to read.
    /// </summary>
    public async Task<Result<EstimateToolRun>> RunAsync(string arguments, bool includeArchived, CancellationToken ct)
    {
        if (!ToolJson.TryRead(arguments, out var root))
        {
            return EstimateToolRun.Unreadable("Argumentele nu sunt JSON.");
        }

        var key = ToolJson.Text(root, "key");
        var text = ToolJson.Text(root, "text");
        if ((key is null) == (text is null))
        {
            return EstimateToolRun.Unreadable(key is null
                ? "Lipsește key, cheia unui task, sau text, un task încă necreat."
                : "Dă key, cheia unui task, sau text, un task încă necreat, nu amândouă.");
        }

        TaskItemDto? asked = null;
        string? projectKey = null;
        var askedArchived = false;
        if (key is not null)
        {
            // Archived or not: an archived task is told apart from one that isn't there, as get_task tells them.
            var found = await db.FindByKey(key, includeArchived: true, ct);
            asked = found is null ? null : await db.ReadTask(found.Id, currentUser, includeArchived: true, workedTime, ct);
            if (found is null || asked is null)
            {
                return EstimateToolRun.Without(new { error = "task_not_found", asked = key, message = "Niciun task cu această cheie. Nu s-a căutat nimic." });
            }

            if (!includeArchived && (found.Archived || found.ProjectArchived))
            {
                return EstimateToolRun.Without(new
                {
                    error = "task_archived",
                    asked = key,
                    message = "Task-ul e arhivat sau e într-un proiect arhivat. Vine doar dacă cel care întreabă cere și arhivatele. Nu s-a căutat nimic.",
                });
            }

            projectKey = found.ProjectKey;
            askedArchived = found.Archived || found.ProjectArchived;
        }
        else if (text!.Length > MaxText)
        {
            text = text[..MaxText];
        }

        // The text the task's own vector was made from (TaskText), so the search reads the task as it reads every other.
        var searched = asked is null
            ? text!
            : asked.Description is null ? asked.Title : asked.Title + TaskText.Separator + asked.Description;
        var similar = await finder.FindAsync(
            new SearchCriteria(searched, IncludeArchived: includeArchived, Limit: MaxSimilar, FinishedAndWorked: true, ExceptTaskId: asked?.Id),
            ct);
        if (similar.IsFailure)
        {
            return similar.Error;
        }

        var ids = similar.Value.Tasks.Select(task => task.Id).ToList();
        var times = await db.TaskItems.IgnoreQueryFilters()
            .Where(task => ids.Contains(task.Id))
            .Select(task => new { task.Id, task.WorkedSeconds, task.EstimatedMinutes })
            .ToDictionaryAsync(task => task.Id, ct);
        List<Similar> alike =
        [
            .. similar.Value.Tasks
                .Where(task => times.ContainsKey(task.Id))
                .Select(task => new Similar(task, times[task.Id].WorkedSeconds, Seconds(times[task.Id].EstimatedMinutes))),
        ];
        var figures = Figures.Of(alike, Seconds(asked?.EstimatedMinutes));
        logger.LogInformation(
            "The estimate found {SimilarCount} similar finished tasks with time worked, {EstimatedCount} of them with an estimate; history too small: {TooSmall}",
            alike.Count,
            figures.Estimated,
            figures.TooSmall);

        var zone = schedule.Value.Zone();
        var cut = asked?.Description is { Length: > GetTaskTool.MaxDescriptionLength };
        var content = ToolJson.WriteShort(new
        {
            task = asked is null ? null : new
            {
                asked.Key,
                asked.Title,
                description = cut ? asked.Description![..GetTaskTool.MaxDescriptionLength] + "…" : asked.Description,
                description_cut = cut ? true : (bool?)null,
                project = $"{asked.ProjectName} ({projectKey})",
                column = asked.ColumnName,
                estimated = asked.EstimatedMinutes is { } minutes ? ToolDurations.Worked(minutes * 60L) : null,
                worked = asked.WorkedSeconds > 0 ? ToolDurations.Worked(asked.WorkedSeconds) : null,
                completed = asked.CompletedAt is { } completed ? ToolPeriod.Day(completed, zone) : null,
            },
            similar_found = alike.Count,
            // Under the threshold a task's own time would be a duration too, so it isn't written.
            similar = alike.Select(one => new
            {
                one.Task.Key,
                one.Task.Title,
                project = $"{one.Task.ProjectName} ({one.Task.ProjectKey})",
                worked = figures.TooSmall ? null : ToolDurations.Worked(one.Worked),
                estimated = figures.TooSmall || one.Estimated is not { } estimated ? null : ToolDurations.Worked(estimated),
            }),
            worked_time = figures.TooSmall ? null : new
            {
                median = ToolDurations.Worked(figures.Median),
                p25 = ToolDurations.Worked(figures.Low),
                p75 = ToolDurations.Worked(figures.High),
            },
            over_estimate = figures.Ratio is { } ratio ? new { times = ToolDurations.Times(ratio), tasks = figures.Estimated } : null,
            over_estimate_missing = figures.TooSmall || figures.Ratio is not null ? null : WithoutEstimates(figures.Estimated),
            from_estimate = figures.FromEstimate is { } fromEstimate ? ToolDurations.Worked(fromEstimate) : null,
            history_too_small = figures.TooSmall ? true : (bool?)null,
            message = figures.TooSmall ? TooSmall(alike.Count) : null,
            archived_included = includeArchived,
        });

        List<ToolTask> tasks = [];
        if (asked is not null)
        {
            tasks.Add(new ToolTask(asked.Id, asked.Key, asked.Title, asked.ProjectId, projectKey!, asked.ProjectName, askedArchived));
        }

        tasks.AddRange(alike.Select(one => new ToolTask(
            one.Task.Id, one.Task.Key, one.Task.Title, one.Task.ProjectId, one.Task.ProjectKey, one.Task.ProjectName, one.Task.Archived)));
        return new EstimateToolRun(
            content,
            Failed: false,
            tasks,
            similar.Value.Tokens,
            similar.Value.CostUsd,
            new FigureFilters(FigureFilters.Duration, null, null, null, null, null) { Task = asked?.Key, Text = text, Similar = alike.Count });
    }

    /// <summary>Why there is no duration: how many similar tasks were found, in Romanian.</summary>
    private static string TooSmall(int count) => count switch
    {
        0 => "Niciun task terminat, cu timp lucrat, n-a fost găsit: istoricul e prea mic pentru o durată.",
        1 => "Doar 1 task terminat, cu timp lucrat, a fost găsit: istoricul e prea mic pentru o durată.",
        _ => $"Doar {count} task-uri terminate, cu timp lucrat, au fost găsite: istoricul e prea mic pentru o durată.",
    };

    /// <summary>Why there is no ratio to the estimate: how many of the similar tasks have one, in Romanian.</summary>
    private static string WithoutEstimates(int count) => count switch
    {
        0 => "Niciunul dintre ele n-are estimare, deci lipsește raportul față de estimare.",
        1 => "Doar unul dintre ele are estimare: prea puține pentru raportul față de estimare.",
        _ => $"Doar {count} dintre ele au estimare: prea puține pentru raportul față de estimare.",
    };

    /// <summary>An estimate in seconds; null without one, as for a zero.</summary>
    private static long? Seconds(int? minutes) => minutes is { } given && given > 0 ? given * 60L : null;

    /// <summary>A similar task, with its worked time and its estimate in seconds, null without one.</summary>
    private sealed record Similar(FoundTask Task, long Worked, long? Estimated);

    /// <summary>
    /// The figures of the similar tasks (SPEC section 27.3): the median and the 25th and 75th percentiles of their worked
    /// time, in seconds, from MinSimilar of them up; the median of their worked time against their estimate, from
    /// MinSimilar of them with one up; and that times the estimate of the task asked about, when it has one.
    /// </summary>
    private sealed record Figures(bool TooSmall, long Median, long Low, long High, int Estimated, double? Ratio, long? FromEstimate)
    {
        public static Figures Of(IReadOnlyList<Similar> similar, long? estimate)
        {
            List<double> ratios = [.. similar.Where(one => one.Estimated is not null).Select(one => one.Worked / (double)one.Estimated!.Value)];
            if (similar.Count < MinSimilar)
            {
                return new Figures(true, 0, 0, 0, ratios.Count, null, null);
            }

            List<double> worked = [.. similar.Select(one => (double)one.Worked)];
            double? ratio = ratios.Count >= MinSimilar ? Percentiles.Of(ratios, 0.5) : null;
            return new Figures(
                false,
                Seconds(Percentiles.Of(worked, 0.5)),
                Seconds(Percentiles.Of(worked, 0.25)),
                Seconds(Percentiles.Of(worked, 0.75)),
                ratios.Count,
                ratio,
                estimate is { } given && ratio is { } times ? Seconds(given * times) : null);
        }

        private static long Seconds(double seconds) => (long)Math.Round(seconds, MidpointRounding.AwayFromZero);
    }
}

/// <summary>
/// What one call of the tool gives: the content for the model, the tasks it holds (the one asked about by key and
/// the similar ones), which alone can become sources, the tokens the search used and what they cost, and the
/// figures, null for a call that searched nothing. Failed tells the model the call itself was wrong.
/// </summary>
public sealed record EstimateToolRun(
    string Content,
    bool Failed,
    IReadOnlyList<ToolTask> Tasks,
    int Tokens,
    decimal CostUsd,
    FigureFilters? Figures)
{
    public static EstimateToolRun Unreadable(string problem) =>
        new(ToolJson.Write(new { error = "invalid_arguments", message = problem }), Failed: true, [], 0, 0m, null);

    public static EstimateToolRun Without(object content) => new(ToolJson.Write(content), Failed: false, [], 0, 0m, null);
}
