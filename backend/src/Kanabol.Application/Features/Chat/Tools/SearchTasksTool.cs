using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// The search by meaning as a tool of the chat model (SPEC section 20.3). The model writes the arguments: the text,
/// and, only when the question names them, a project by key or name, a person by name and a period of days, on the
/// date of creation or of completion. It never sends or gets an id. A project or a person that isn't found goes
/// back to the model as not found, with the names that exist, and nothing is searched: a search without the filter
/// asked for would answer another question. Archived tasks come only when the person asked for them in the
/// request, never by an argument. The search itself is TaskFinder's, the one behind POST /api/search/tasks.
/// </summary>
public sealed class SearchTasksTool(IAppDbContext db, TaskFinder finder, IOptions<ScheduleOptions> schedule)
{
    public const string Name = "search_tasks";

    /// <summary>What the model gets when it doesn't say how many: enough to answer from, few enough to stay cheap.</summary>
    public const int DefaultLimit = 5;

    public const int MaxLimit = 10;

    /// <summary>Longer descriptions are cut: each result is paid as input again in every later round.</summary>
    public const int MaxDescriptionLength = 500;

    /// <summary>How many existing names go back to the model when the one it asked for isn't found.</summary>
    public const int MaxNamesOffered = 10;

    private const string DayFormat = "yyyy-MM-dd";

    // Romanian stays readable instead of \uXXXX, which would cost several tokens for every letter with a diacritic.
    private static readonly JsonSerializerOptions _json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public static ChatTool Definition { get; } = new(
        Name,
        "Caută task-uri după înțeles, în toate proiectele. Întoarce task-urile cele mai apropiate de textul căutat, cu cheia, "
        + "titlul, descrierea, proiectul, coloana, asignații și datele lor. Poți căuta de mai multe ori, cu texte diferite. "
        + "Asignații sunt cei cărora le e dat task-ul, nu neapărat cei care au făcut munca.",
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
            return SearchToolRun.Unreadable(Json(new { error = "invalid_arguments", message = problem }));
        }

        var zone = schedule.Value.Zone();
        var projects = await db.Projects.IgnoreQueryFilters()
            .Where(project => includeArchived || project.ArchivedAt == null)
            .OrderBy(project => project.Name)
            .Select(project => new Named(project.Id, project.Name, project.Key))
            .ToListAsync(ct);
        Named? project = null;
        if (asked.Project is not null && (project = Match(asked.Project, projects, byKey: true)) is null)
        {
            return SearchToolRun.NotFound(Json(new
            {
                error = "project_not_found",
                asked = asked.Project,
                projects = Offered(asked.Project, projects).Select(one => new { one.Key, one.Name }),
                message = "Niciun proiect cu această cheie sau cu acest nume. Nu s-a căutat nimic.",
            }));
        }

        Named? person = null;
        if (asked.Person is not null)
        {
            var people = await db.Users.OrderBy(user => user.DisplayName).Select(user => new Named(user.Id, user.DisplayName, null)).ToListAsync(ct);
            if ((person = Match(asked.Person, people, byKey: false)) is null)
            {
                return SearchToolRun.NotFound(Json(new
                {
                    error = "person_not_found",
                    asked = asked.Person,
                    people = Offered(asked.Person, people).Select(one => one.Name),
                    message = "Niciun om sau mai mulți oameni cu acest nume. Nu s-a căutat nimic.",
                }));
            }
        }

        var found = await finder.FindAsync(
            new SearchCriteria(
                asked.Query,
                project?.Id,
                person?.Id,
                asked.From is { } from ? StartOf(from, zone) : null,
                asked.To is { } to ? StartOf(to.AddDays(1), zone) : null,
                asked.Date,
                includeArchived,
                asked.Limit),
            ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var filters = new SearchFilters(asked.Query, project?.Label, person?.Name, asked.From, asked.To, asked.Date, includeArchived);
        var content = Json(new
        {
            tasks = found.Value.Tasks.Select(task => new
            {
                task.Key,
                task.Title,
                description = Cut(task.Description),
                project = $"{task.ProjectName} ({task.ProjectKey})",
                task.Column,
                task.Assignees,
                created = Day(task.CreatedAt, zone),
                completed = task.CompletedAt is { } completed ? Day(completed, zone) : null,
                task.Archived,
            }),
            searched = new
            {
                query = filters.Query,
                project = filters.Project,
                person = filters.Person,
                from = filters.From?.ToString(DayFormat, CultureInfo.InvariantCulture),
                to = filters.To?.ToString(DayFormat, CultureInfo.InvariantCulture),
                date = filters.From is null && filters.To is null ? null : filters.Date.ToString().ToLowerInvariant(),
                archived_included = filters.IncludeArchived,
            },
        });
        return new SearchToolRun(content, Failed: false, found.Value.Tasks, found.Value.Tokens, filters);
    }

    private static string Json(object value) => JsonSerializer.Serialize(value, _json);

    private static string? Cut(string? description) =>
        description is null || description.Length <= MaxDescriptionLength ? description : description[..MaxDescriptionLength] + "…";

    private static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // In UTC: PostgreSQL takes an instant only so.
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }

    private static string Day(DateTimeOffset instant, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(instant, zone).ToString(DayFormat, CultureInfo.InvariantCulture);

    /// <summary>The one it names: by key, by the whole name, or the only one whose name has every word asked for.</summary>
    private static Named? Match(string asked, IReadOnlyList<Named> all, bool byKey)
    {
        var wanted = Plain(asked);
        if (byKey && all.FirstOrDefault(one => Plain(one.Key!) == wanted) is { } keyed)
        {
            return keyed;
        }

        var exact = all.Where(one => Plain(one.Name) == wanted).ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        var words = wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var partial = all.Where(one => words.All(word => Plain(one.Name).Split(' ').Contains(word))).ToList();
        return exact.Count == 0 && partial.Count == 1 ? partial[0] : null;
    }

    /// <summary>The names that share a word with the one asked for; when none does, the first ones in order.</summary>
    private static List<Named> Offered(string asked, IReadOnlyList<Named> all)
    {
        var words = Plain(asked).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var close = all.Where(one => words.Any(word => Plain(one.Name).Contains(word, StringComparison.Ordinal))).ToList();
        return [.. (close.Count > 0 ? close : all).Take(MaxNamesOffered)];
    }

    /// <summary>Lower case, without diacritics and with single spaces, so "Stefan" finds "Ștefan".</summary>
    private static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var letter in text.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
            {
                plain.Append(char.ToLowerInvariant(letter));
            }
        }

        return string.Join(' ', plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private sealed record Named(Guid Id, string Name, string? Key)
    {
        public string Label => Key is null ? Name : $"{Name} ({Key})";
    }

    private sealed record Arguments(string Query, string? Project, string? Person, DateOnly? From, DateOnly? To, SearchDate Date, int Limit)
    {
        public static bool TryRead(string json, out Arguments arguments, out string problem)
        {
            arguments = null!;
            problem = "";
            JsonElement root;
            try
            {
                root = JsonSerializer.Deserialize<JsonElement>(json);
            }
            catch (JsonException)
            {
                problem = "Argumentele nu sunt JSON.";
                return false;
            }

            if (root.ValueKind != JsonValueKind.Object || Text(root, "query") is not { } query)
            {
                problem = "Lipsește query, textul de căutat.";
                return false;
            }

            if (!Day(root, "from", out var from) || !Day(root, "to", out var to))
            {
                problem = "from și to sunt zile scrise ca AAAA-LL-ZZ.";
                return false;
            }

            if (from is not null && to is not null && to < from)
            {
                problem = "Perioada se termină înainte să înceapă: to e înaintea lui from.";
                return false;
            }

            var date = SearchDate.Created;
            if (Text(root, "date") is { } kind)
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
            arguments = new Arguments(query.Length > MaxQuery ? query[..MaxQuery] : query, Text(root, "project"), Text(root, "person"), from, to, date, limit);
            return true;
        }

        private static string? Text(JsonElement root, string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
                ? value.GetString()!.Trim()
                : null;

        private static bool Day(JsonElement root, string name, out DateOnly? day)
        {
            day = null;
            if (Text(root, name) is not { } written)
            {
                return true;
            }

            if (!DateOnly.TryParseExact(written, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var read))
            {
                return false;
            }

            day = read;
            return true;
        }
    }
}

/// <summary>
/// What one call of the tool gives: the content for the model, the tasks it holds, which alone can become sources
/// of the answer, the tokens the search used, and the filters it ran with. Failed tells the model the call
/// itself was wrong, so it can write it again.
/// </summary>
public sealed record SearchToolRun(string Content, bool Failed, IReadOnlyList<FoundTask> Tasks, int Tokens, SearchFilters? Filters)
{
    public static SearchToolRun Unreadable(string content) => new(content, Failed: true, [], 0, null);

    public static SearchToolRun NotFound(string content) => new(content, Failed: false, [], 0, null);
}

/// <summary>The filters one search ran with, in the words the answer shows: names, days, and the date the period is on.</summary>
public sealed record SearchFilters(string Query, string? Project, string? Person, DateOnly? From, DateOnly? To, SearchDate Date, bool IncludeArchived);
