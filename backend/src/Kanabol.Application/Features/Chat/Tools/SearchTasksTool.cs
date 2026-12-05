using System.Text.Json;
using System.Text.Json.Serialization;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Settings;
using Kanabol.Domain.Search;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// The search by meaning as a tool of the chat model (SPEC section 20.3). The model writes the arguments: the text,
/// and, only when the question names them, a project by key or name, a person by name and a period of days, on the
/// date of creation or of completion. It never sends or gets an id. A project or a person that isn't found goes
/// back to the model as not found, with the names that exist, and nothing is searched: a search without the filter
/// asked for would answer another question. Archived tasks come only when the person asked for them in the
/// request, never by an argument. The search itself is TaskFinder's, the one behind POST /api/search/tasks. The names
/// and the period are read as for every tool of the chat, by ToolNames and ToolPeriod. A task found by a comment
/// or a file comes with that text, cut as a description, and where it was (SPEC section 26.6).
/// </summary>
public sealed class SearchTasksTool(ToolNames names, TaskFinder finder, IOptions<ScheduleOptions> schedule) : IChatTool
{
    public const string Name = "search_tasks";

    /// <summary>What the model gets when it doesn't say how many: enough to answer from, few enough to stay cheap.</summary>
    public const int DefaultLimit = 5;

    public const int MaxLimit = 10;

    /// <summary>
    /// Longer descriptions are cut, and so are a comment or a file's chunk that matched: each result is paid as input
    /// again in every later round.
    /// </summary>
    public const int MaxDescriptionLength = 500;

    public static ChatTool Definition { get; } = new(
        Name,
        "Caută task-uri după înțeles, în toate proiectele. Întoarce task-urile cele mai apropiate de textul căutat, cu cheia, "
        + "titlul, descrierea, proiectul, coloana, asignații și datele lor. Poți căuta de mai multe ori, cu texte diferite. "
        + "Asignații sunt cei cărora le e dat task-ul, nu neapărat cei care au făcut munca. Un task poate fi găsit și după un comentariu "
        + "sau un fișier al lui: atunci are found_in (comment sau file) și textul potrivit, în comment, cu autorul și data, sau în file, cu numele fișierului.",
        """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "Ce se caută, scris ca titlul unui task: numește lucrul, nu întrebarea." },
            "project": { "type": "string", "description": "Proiectul, după cheie sau nume. Doar dacă întrebarea numește un proiect." },
            "person": { "type": "string", "description": "Numele omului căruia îi sunt date task-urile. Doar dacă întrebarea numește un om." },
            "from": { "type": "string", "description": "Prima zi a perioadei, ca AAAA-LL-ZZ. Doar dacă întrebarea are o perioadă." },
            "to": { "type": "string", "description": "Ultima zi a perioadei, inclusă, ca AAAA-LL-ZZ." },
            "date": { "type": "string", "enum": ["created", "completed"], "description": "Data pe care se aplică perioada: created pentru task-urile create atunci, completed pentru cele terminate atunci. Implicit created." },
            "limit": { "type": "integer", "description": "Câte task-uri să întoarcă, de la 1 la 10. Implicit 5." }
          },
          "required": ["query"]
        }
        """);

    /// <summary>
    /// One call of the model. A failure is only what stops the whole answer: the search turned off, or the embedding
    /// model not answering. Arguments that can't be read, a name that isn't found and a search that finds nothing are
    /// all results for the model to read.
    /// </summary>
    public async Task<Result<SearchToolRun>> RunAsync(string arguments, bool includeArchived, CancellationToken ct)
    {
        if (!Arguments.TryRead(arguments, out var asked, out var problem))
        {
            return SearchToolRun.Unreadable(ToolJson.Write(new { error = "invalid_arguments", message = problem }));
        }

        var named = await names.FindAsync(asked.Project, asked.Person, includeArchived, "Nu s-a căutat nimic.", ct);
        if (named.NotFound is { } notFound)
        {
            return SearchToolRun.NotFound(notFound);
        }

        var zone = schedule.Value.Zone();
        var found = await finder.FindAsync(
            new SearchCriteria(
                asked.Query,
                named.Project?.Id,
                named.Person?.Id,
                // In UTC: PostgreSQL takes an instant only so.
                asked.Period.Start(zone)?.ToUniversalTime(),
                asked.Period.End(zone)?.ToUniversalTime(),
                asked.Date,
                includeArchived,
                asked.Limit),
            ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var filters = new SearchFilters(asked.Query, named.Project?.Label, named.Person?.Name, asked.Period.From, asked.Period.To, asked.Date, includeArchived);
        var content = ToolJson.Write(new
        {
            tasks = found.Value.Tasks.Select(task => new FoundForModel(
                task.Key,
                task.Title,
                Cut(task.Description),
                $"{task.ProjectName} ({task.ProjectKey})",
                task.Column,
                task.Assignees,
                ToolPeriod.Day(task.CreatedAt, zone),
                task.CompletedAt is { } completed ? ToolPeriod.Day(completed, zone) : null,
                task.Archived,
                task.FoundIn?.Kind.ToString().ToLowerInvariant(),
                task.FoundIn is { Kind: EmbeddingSource.Comment } comment
                    ? new CommentForModel(comment.Author!, ToolPeriod.Day(comment.At!.Value, zone), Cut(comment.Text)!)
                    : null,
                task.FoundIn is { Kind: EmbeddingSource.File } file ? new FileForModel(file.FileName!, Cut(file.Text)!) : null)),
            searched = new
            {
                query = filters.Query,
                project = filters.Project,
                person = filters.Person,
                from = filters.From is { } from ? ToolPeriod.Written(from) : null,
                to = filters.To is { } to ? ToolPeriod.Written(to) : null,
                date = filters.From is null && filters.To is null ? null : filters.Date.ToString().ToLowerInvariant(),
                archived_included = filters.IncludeArchived,
            },
        });
        return new SearchToolRun(content, Failed: false, found.Value.Tasks, found.Value.Tokens, found.Value.CostUsd, filters);
    }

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
            Tasks =
            [
                .. run.Value.Tasks.Select(task => new ToolTask(task.Id, task.Key, task.Title, task.ProjectId, task.ProjectKey, task.ProjectName, task.Archived)
                {
                    Distance = task.Distance,
                    FoundIn = task.FoundIn,
                }),
            ],
            SearchTokens = run.Value.Tokens,
            SearchCostUsd = run.Value.CostUsd,
            Search = run.Value.Filters,
        };
    }

    private static string? Cut(string? text) =>
        text is null || text.Length <= MaxDescriptionLength ? text : text[..MaxDescriptionLength] + "…";

    /// <summary>
    /// A task as the model reads it, in the order it always had. Where it was found is written only for a comment or a
    /// file: three nulls on every other task would be paid at every later round.
    /// </summary>
    private sealed record FoundForModel(
        string Key,
        string Title,
        string? Description,
        string Project,
        string Column,
        IReadOnlyList<string> Assignees,
        string Created,
        string? Completed,
        bool Archived,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FoundIn,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CommentForModel? Comment,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FileForModel? File);

    /// <summary>The comment that matched, its author a name the loop hides behind an alias like any other.</summary>
    private sealed record CommentForModel(string Author, string Date, string Text);

    private sealed record FileForModel(string Name, string Text);

    private sealed record Arguments(string Query, string? Project, string? Person, ToolPeriod Period, SearchDate Date, int Limit)
    {
        public static bool TryRead(string json, out Arguments arguments, out string problem)
        {
            arguments = null!;
            if (!ToolJson.TryRead(json, out var root))
            {
                problem = "Argumentele nu sunt JSON.";
                return false;
            }

            if (ToolJson.Text(root, "query") is not { } query)
            {
                problem = "Lipsește query, textul de căutat.";
                return false;
            }

            if (!ToolPeriod.TryRead(root, out var period, out problem))
            {
                return false;
            }

            var date = SearchDate.Created;
            if (ToolJson.Text(root, "date") is { } kind)
            {
                if (kind is not ("created" or "completed"))
                {
                    problem = "date e created sau completed.";
                    return false;
                }

                date = kind == "completed" ? SearchDate.Completed : SearchDate.Created;
            }

            var limit = root.TryGetProperty("limit", out var given) && given.ValueKind == JsonValueKind.Number && given.TryGetInt32(out var number)
                ? Math.Clamp(number, 1, MaxLimit)
                : DefaultLimit;
            const int MaxQuery = 1000;
            arguments = new Arguments(query.Length > MaxQuery ? query[..MaxQuery] : query, ToolJson.Text(root, "project"), ToolJson.Text(root, "person"), period, date, limit);
            return true;
        }
    }
}

/// <summary>
/// What one call of the tool gives: the content for the model, the tasks it holds, which alone can become sources
/// of the answer, the tokens the search used and what they cost, and the filters it ran with. Failed tells the
/// model the call itself was wrong, so it can write it again.
/// </summary>
public sealed record SearchToolRun(
    string Content,
    bool Failed,
    IReadOnlyList<FoundTask> Tasks,
    int Tokens,
    decimal CostUsd,
    SearchFilters? Filters)
{
    public static SearchToolRun Unreadable(string content) => new(content, Failed: true, [], 0, 0m, null);

    public static SearchToolRun NotFound(string content) => new(content, Failed: false, [], 0, 0m, null);
}

/// <summary>The filters one search ran with, in the words the answer shows: names, days, and the date the period is on.</summary>
public sealed record SearchFilters(string Query, string? Project, string? Person, DateOnly? From, DateOnly? To, SearchDate Date, bool IncludeArchived);
