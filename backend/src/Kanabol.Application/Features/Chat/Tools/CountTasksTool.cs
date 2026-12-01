using Kanabol.Application.Abstractions;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Reports;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// The count of the tasks as they are now, as a tool of the chat model (SPEC section 21.4): how many are open and
/// how many done, by project and by column, and the open ones by priority. It has no period: the reports count
/// what was finished in one, and none of them says how many tasks there are. The model asks, and this code runs
/// the application's own reading; it never counts from what a search gave back. The project and the person come by
/// name, as for every tool. Archived tasks and archived projects aren't counted, whatever the request says about
/// archived tasks, so an archived project isn't found either. The result stays short, as the report tool's does.
/// </summary>
public sealed class CountTasksTool(ToolNames names, TaskCountsReport counts) : IChatTool
{
    public const string Name = "count_tasks";

    public static ChatTool Definition { get; } = new(
        Name,
        "Numără task-urile așa cum sunt acum, nu pe o perioadă: câte sunt deschise (neterminate) și câte terminate, pe proiecte "
        + "și pe coloanele fiecăruia, și cele deschise pe prioritate. Task-urile arhivate și proiectele arhivate nu se numără. "
        + "Pentru ce s-a terminat într-o perioadă folosește get_report.",
        """
        {
          "type": "object",
          "properties": {
            "project": { "type": "string", "description": "Proiectul, după cheie sau nume. Doar dacă întrebarea numește un proiect." },
            "person": { "type": "string", "description": "Numele omului căruia îi sunt date task-urile. Doar dacă întrebarea numește un om." }
          }
        }
        """);

    ChatTool IChatTool.Definition => Definition;

    /// <summary>Nothing archived is counted, whatever the request says about archived tasks.</summary>
    async Task<Result<ToolRun>> IChatTool.RunAsync(string arguments, bool includeArchived, CancellationToken ct)
    {
        var run = await RunAsync(arguments, ct);
        return new ToolRun(run.Content, run.Failed)
        {
            Figures = run.Filters is { } ran ? new FigureFilters(FigureFilters.TasksNow, ran.Project, ran.Person, null, null, null) : null,
        };
    }

    /// <summary>One call of the model. Arguments that can't be read and a name that isn't found are results for the model to read.</summary>
    public async Task<CountToolRun> RunAsync(string arguments, CancellationToken ct)
    {
        if (!ToolJson.TryRead(arguments, out var root))
        {
            return new CountToolRun(ToolJson.Write(new { error = "invalid_arguments", message = "Argumentele nu sunt JSON." }), Failed: true, null);
        }

        var named = await names.FindAsync(ToolJson.Text(root, "project"), ToolJson.Text(root, "person"), includeArchived: false, "Nu s-a numărat nimic.", ct);
        if (named.NotFound is { } notFound)
        {
            return new CountToolRun(notFound, Failed: false, null);
        }

        var report = await counts.ReadAsync(named.Project?.Id, named.Person?.Id, ct);
        var filters = new CountFilters(named.Project?.Label, named.Person?.Name);
        var content = ToolJson.Write(
            new { project = filters.Project, person = filters.Person },
            new
            {
                report.Open,
                report.Done,
                open_by_priority = report.OpenByPriority.Count == 0 ? null : report.OpenByPriority.ToDictionary(row => row.Priority.ToString(), row => row.Count),
                by_project = report.ByProject.Take(ReportTool.MaxRows).Select(project => new
                {
                    project = $"{project.Name} ({project.Key})",
                    project.Open,
                    project.Done,
                    // The columns that have something, in the board's order.
                    columns = project.Columns.Where(column => column.Count > 0).ToDictionary(column => column.Name, column => column.Count),
                }),
                projects_not_listed = report.ByProject.Count > ReportTool.MaxRows ? report.ByProject.Count - ReportTool.MaxRows : (int?)null,
            });
        return new CountToolRun(content, Failed: false, filters);
    }
}

/// <summary>
/// What one call of the tool gives: the content for the model and the filters the count ran with, null when it
/// didn't run. Failed tells the model the call itself was wrong, so it can write it again.
/// </summary>
public sealed record CountToolRun(string Content, bool Failed, CountFilters? Filters);

/// <summary>The filters one count ran with, in the words the answer shows.</summary>
public sealed record CountFilters(string? Project, string? Person);
