using System.Globalization;
using System.Text;
using Kanabol.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// The project and the person a tool's arguments name (SPEC sections 20.3 and 21.2), looked up the same way for every
/// tool. The model never sends an id: a project comes by key or by name, a person by name, in any case and with or
/// without diacritics. A name that isn't found, or that two people share, goes back to the model as not found, with
/// the names that exist, and the tool runs nothing: an answer without the filter asked for would answer another
/// question. It says whether those names share a word with the one asked for (alike), since the model gets each
/// person as an alias and can't see it (SPEC section 26.8). Archived projects are found only when the person asked
/// for the archived ones.
/// </summary>
public sealed class ToolNames(IAppDbContext db)
{
    /// <summary>How many existing names go back to the model when the one it asked for isn't found.</summary>
    public const int MaxOffered = 10;

    /// <summary>
    /// Either argument may be null, and is then not looked up. nothingRan ends the message of a name that isn't
    /// found, in the tool's own words: what it didn't do.
    /// </summary>
    public async Task<ToolNamesFound> FindAsync(string? project, string? person, bool includeArchived, string nothingRan, CancellationToken ct)
    {
        ToolName? foundProject = null;
        if (project is not null)
        {
            var projects = await db.Projects.IgnoreQueryFilters()
                .Where(one => includeArchived || one.ArchivedAt == null)
                .OrderBy(one => one.Name)
                .Select(one => new ToolName(one.Id, one.Name, one.Key))
                .ToListAsync(ct);
            if ((foundProject = Match(project, projects, byKey: true)) is null)
            {
                var (offered, alike) = Offered(project, projects);
                return ToolNamesFound.Without(ToolJson.Write(new
                {
                    error = "project_not_found",
                    asked = project,
                    projects = offered.Select(one => new { one.Key, one.Name }),
                    alike,
                    message = $"Niciun proiect cu această cheie sau cu acest nume. {Alike(alike, people: false)} {nothingRan}",
                }));
            }
        }

        ToolName? foundPerson = null;
        if (person is not null)
        {
            var people = await db.Users.OrderBy(user => user.DisplayName).Select(user => new ToolName(user.Id, user.DisplayName, null)).ToListAsync(ct);
            if ((foundPerson = Match(person, people, byKey: false)) is null)
            {
                var (offered, alike) = Offered(person, people);
                return ToolNamesFound.Without(ToolJson.Write(new
                {
                    error = "person_not_found",
                    asked = person,
                    people = offered.Select(one => one.Name),
                    alike,
                    message = $"Niciun om sau mai mulți oameni cu acest nume. {Alike(alike, people: true)} {nothingRan}",
                }));
            }
        }

        return new ToolNamesFound(foundProject, foundPerson, null);
    }

    /// <summary>The one it names: by key, by the whole name, or the only one whose name has every word asked for.</summary>
    private static ToolName? Match(string asked, IReadOnlyList<ToolName> all, bool byKey)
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

    /// <summary>
    /// The names that share a word with the one asked for, alike; when none does, the first ones in order, which
    /// aren't. A word asked for that is part of a word of the name counts: "Ionesc" shares one with "Ionescu".
    /// </summary>
    private static (List<ToolName> Offered, bool Alike) Offered(string asked, IReadOnlyList<ToolName> all)
    {
        var words = Plain(asked).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var close = all.Where(one => words.Any(word => Plain(one.Name).Contains(word, StringComparison.Ordinal))).ToList();
        return close.Count > 0 ? ([.. close.Take(MaxOffered)], true) : ([.. all.Take(MaxOffered)], false);
    }

    /// <summary>What the model can't see behind an alias: whether the names offered look like the one asked for.</summary>
    private static string Alike(bool alike, bool people) => (alike, people) switch
    {
        (true, true) => "Oamenii de mai jos au un cuvânt din numele cerut: poate fi unul dintre ei, scris altfel, dar nu e sigur.",
        (true, false) => "Proiectele de mai jos au un cuvânt din numele cerut: poate fi unul dintre ele, scris altfel, dar nu e sigur.",
        (false, true) => "Oamenii de mai jos sunt primii din listă: niciunul nu are vreun cuvânt din numele cerut.",
        (false, false) => "Proiectele de mai jos sunt primele din listă: niciunul nu are vreun cuvânt din numele cerut.",
    };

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
}

/// <summary>A project or a person found by name. Key is the project's, and null for a person.</summary>
public sealed record ToolName(Guid Id, string Name, string? Key)
{
    /// <summary>As the answer shows it: "Suport clienți (SUP)" for a project, the name alone for a person.</summary>
    public string Label => Key is null ? Name : $"{Name} ({Key})";
}

/// <summary>
/// What the names of one call came to. NotFound is the content for the model when a name it gave isn't there, and
/// then the tool sends it back as it is and runs nothing. Otherwise each of the two is the one found, or null when
/// the arguments didn't name one.
/// </summary>
public sealed record ToolNamesFound(ToolName? Project, ToolName? Person, string? NotFound)
{
    public static ToolNamesFound Without(string content) => new(null, null, content);
}
