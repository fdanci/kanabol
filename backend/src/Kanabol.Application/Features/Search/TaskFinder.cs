using Kanabol.Application.Abstractions;
using Kanabol.Application.Common;
using Kanabol.Domain.Search;
using Kanabol.Domain.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Search;

/// <summary>
/// The one search by meaning (SPEC sections 19.6, 20.3 and 26.6), behind POST /api/search/tasks and behind the
/// chat's search tool, so the two can't drift apart. The text is vectorized by the model the tasks were, and only
/// that model's vectors are compared. A task is found by its text nearest to the question, its own, a comment or,
/// with Embeddings:FilesEnabled, a chunk of a file, and comes with what matched. The text's call is recorded before
/// the search, so it counts whatever comes after. No result is dropped for its distance. The logs hold numbers,
/// never the text.
/// </summary>
public sealed class TaskFinder(
    IAppDbContext db,
    IEmbeddingModel model,
    ITaskSearch search,
    IOptions<EmbeddingsOptions> options,
    IClock clock,
    ILogger<TaskFinder> logger)
{
    public async Task<Result<FoundTasks>> FindAsync(SearchCriteria criteria, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return SearchErrors.TurnedOff;
        }

        var text = model.Fit(criteria.Text);
        if (text.Length < criteria.Text.Length)
        {
            logger.LogWarning("The search's question is over the model's limit: only its start goes to the model");
        }

        EmbeddedTexts answer;
        try
        {
            answer = await model.EmbedAsync([text], ct);
            if (answer.Vectors.Count != 1)
            {
                throw new EmbeddingFailedException($"The model answered {answer.Vectors.Count} vectors for one question.");
            }
        }
        catch (EmbeddingFailedException failure)
        {
            // The message has the status, not the question.
            logger.LogWarning("The search's question couldn't be vectorized: {Reason}", failure.Message);
            return SearchErrors.ModelFailed;
        }

        var cost = options.Value.CostOf(answer.Tokens);
        db.EmbeddingCalls.Add(new EmbeddingCall(
            EmbeddingPurpose.Search, model.Name, 1, answer.Tokens, cost, clock.UtcNow));
        await db.SaveChangesAsync(ct);

        var nearest = await search.NearestAsync(
            Filtered(criteria), answer.Vectors[0], model.Name, options.Value.FilesEnabled, criteria.Limit, ct);
        var found = await Found(nearest, ct);
        logger.LogInformation(
            "The search found {TaskCount} tasks, {CommentCount} of them by a comment and {FileCount} by a file, with {TokenCount} tokens for the question",
            found.Count,
            found.Count(task => task.FoundIn?.Kind == EmbeddingSource.Comment),
            found.Count(task => task.FoundIn?.Kind == EmbeddingSource.File),
            answer.Tokens);
        return new FoundTasks(found, answer.Tokens, cost);
    }

    /// <summary>
    /// The ids the filters let through, as a query for the search to put inside its own. Without IncludeArchived, an
    /// archived task and every task of an archived project stay out. The period is on the date the criteria name:
    /// a task that isn't finished has no completion date, so a period of completion leaves it out.
    /// </summary>
    private IQueryable<Guid> Filtered(SearchCriteria criteria)
    {
        var tasks = db.TaskItems.IgnoreQueryFilters();
        if (!criteria.IncludeArchived)
        {
            tasks = tasks.Where(task => task.ArchivedAt == null
                && db.Projects.IgnoreQueryFilters().Any(project => project.Id == task.ProjectId && project.ArchivedAt == null));
        }

        if (criteria.ProjectId is { } projectId)
        {
            tasks = tasks.Where(task => task.ProjectId == projectId);
        }

        if (criteria.AssigneeId is { } assigneeId)
        {
            tasks = tasks.Where(task => task.Assignees.Any(assignee => assignee.UserId == assigneeId));
        }

        if (criteria.From is { } from)
        {
            tasks = criteria.Date == SearchDate.Completed
                ? tasks.Where(task => task.CompletedAt >= from)
                : tasks.Where(task => task.CreatedAt >= from);
        }

        if (criteria.To is { } to)
        {
            tasks = criteria.Date == SearchDate.Completed
                ? tasks.Where(task => task.CompletedAt < to)
                : tasks.Where(task => task.CreatedAt < to);
        }

        if (criteria.FinishedAndWorked)
        {
            tasks = tasks.Where(task => task.CompletedAt != null && task.WorkedSeconds > 0);
        }

        if (criteria.ExceptTaskId is { } except)
        {
            tasks = tasks.Where(task => task.Id != except);
        }

        return tasks.Select(task => task.Id);
    }

    /// <summary>
    /// The tasks behind the distances, in the search's order, with what a reader needs to tell them apart and what
    /// matched: a comment as it is now, with its author and date, not the text kept beside its vector, so a changed
    /// one doesn't go out with its old text until the worker's next run; a file's chunk, with the file's name.
    /// </summary>
    private async Task<List<FoundTask>> Found(IReadOnlyList<TaskDistance> nearest, CancellationToken ct)
    {
        var ids = nearest.Select(found => found.TaskId).ToList();
        var rows = await (
                from task in db.TaskItems.IgnoreQueryFilters()
                join project in db.Projects.IgnoreQueryFilters() on task.ProjectId equals project.Id
                join column in db.BoardColumns on task.ColumnId equals column.Id
                where ids.Contains(task.Id)
                select new
                {
                    task.Id,
                    task.Number,
                    task.Title,
                    task.Description,
                    task.ProjectId,
                    ProjectKey = project.Key,
                    ProjectName = project.Name,
                    Column = column.Name,
                    task.CreatedAt,
                    task.CompletedAt,
                    Archived = task.ArchivedAt != null || project.ArchivedAt != null,
                })
            .ToDictionaryAsync(row => row.Id, ct);
        var assignees = (await (
                    from assignee in db.TaskAssignees
                    join user in db.Users on assignee.UserId equals user.Id
                    where ids.Contains(assignee.TaskId)
                    orderby user.DisplayName
                    select new { assignee.TaskId, user.DisplayName })
                .ToListAsync(ct))
            .ToLookup(row => row.TaskId, row => row.DisplayName);
        var matches = await Matches(nearest, ct);

        return
        [
            .. nearest
                .Where(found => rows.ContainsKey(found.TaskId))
                .Select(found =>
                {
                    var row = rows[found.TaskId];
                    return new FoundTask(
                        row.Id,
                        TaskKey.Format(row.ProjectKey, row.Number),
                        row.Title,
                        row.Description,
                        row.ProjectId,
                        row.ProjectKey,
                        row.ProjectName,
                        row.Column,
                        [.. assignees[row.Id]],
                        row.CreatedAt,
                        row.CompletedAt,
                        row.Archived,
                        found.Distance,
                        matches.GetValueOrDefault(found.EmbeddingId));
                }),
        ];
    }

    /// <summary>What matched, by the row of task_embeddings that did; nothing for a task's own title and description.</summary>
    private async Task<Dictionary<Guid, FoundIn>> Matches(IReadOnlyList<TaskDistance> nearest, CancellationToken ct)
    {
        var comments = nearest.Where(found => found.Source == EmbeddingSource.Comment).Select(found => found.EmbeddingId).ToList();
        var chunks = nearest.Where(found => found.Source == EmbeddingSource.File).Select(found => found.EmbeddingId).ToList();
        var matches = new Dictionary<Guid, FoundIn>();
        if (comments.Count > 0)
        {
            var rows = await (
                    from row in db.TaskEmbeddings
                    join comment in db.Comments on row.CommentId equals comment.Id
                    join user in db.Users.IgnoreQueryFilters() on comment.AuthorId equals user.Id
                    where comments.Contains(row.Id)
                    select new { row.Id, comment.Body, user.DisplayName, comment.CreatedAt })
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                matches[row.Id] = FoundIn.Comment(row.Body, row.DisplayName, row.CreatedAt);
            }
        }

        if (chunks.Count > 0)
        {
            var rows = await (
                    from row in db.TaskEmbeddings
                    join attachment in db.Attachments on row.AttachmentId equals attachment.Id
                    where chunks.Contains(row.Id)
                    select new { row.Id, row.Content, attachment.FileName })
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                matches[row.Id] = FoundIn.File(row.Content, row.FileName);
            }
        }

        return matches;
    }
}

/// <summary>
/// What one search asks for: the text, and the optional filters. The period is [From, To) on the date Date names.
/// The last two are the estimate's (SPEC section 27.2), never the endpoint's: FinishedAndWorked keeps only the tasks
/// finished with some time worked, and ExceptTaskId leaves out the task asked about.
/// </summary>
public sealed record SearchCriteria(
    string Text,
    Guid? ProjectId = null,
    Guid? AssigneeId = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    SearchDate Date = SearchDate.Created,
    bool IncludeArchived = false,
    int Limit = 10,
    bool FinishedAndWorked = false,
    Guid? ExceptTaskId = null);

/// <summary>The date a search's period is on (SPEC section 20.3).</summary>
public enum SearchDate
{
    /// <summary>When the task was created.</summary>
    Created,

    /// <summary>When the task was finished; a task that isn't finished is outside every such period.</summary>
    Completed,
}

/// <summary>The tasks found, nearest first, the tokens the text used and what they cost, as written on the call's row.</summary>
public sealed record FoundTasks(IReadOnlyList<FoundTask> Tasks, int Tokens, decimal CostUsd);

/// <summary>
/// A task found, with its cosine distance to the text: 0 for the same meaning, larger as the texts drift apart.
/// Archived when the task or its project is. The assignees are names, in alphabetical order. FoundIn is what
/// matched, null for the task's own title and description.
/// </summary>
public sealed record FoundTask(
    Guid Id,
    string Key,
    string Title,
    string? Description,
    Guid ProjectId,
    string ProjectKey,
    string ProjectName,
    string Column,
    IReadOnlyList<string> Assignees,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    bool Archived,
    double Distance,
    FoundIn? FoundIn = null);

/// <summary>
/// What a task was found by when it wasn't its own title and description (SPEC section 26.6): a comment, with its
/// author's name and the moment it was written, or a chunk of a file, with the file's name. The text is whole here;
/// whoever sends it on cuts it.
/// </summary>
public sealed record FoundIn(EmbeddingSource Kind, string Text, string? Author, DateTimeOffset? At, string? FileName)
{
    public static FoundIn Comment(string text, string author, DateTimeOffset at) => new(EmbeddingSource.Comment, text, author, at, null);

    public static FoundIn File(string text, string fileName) => new(EmbeddingSource.File, text, null, null, fileName);
}
