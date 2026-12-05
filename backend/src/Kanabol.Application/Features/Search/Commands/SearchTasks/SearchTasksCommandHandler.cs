using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Search.Commands.SearchTasks;

/// <summary>
/// For chat.use, checked on the endpoint, which reads over every project on its own (SPEC section 19.6), archived
/// tasks too when asked. A project asked for has to exist; an assignee can be anyone, as in the reports. The search
/// itself is TaskFinder's, the same one the chat's tool runs.
/// </summary>
public sealed class SearchTasksCommandHandler(
    IAppDbContext db,
    TaskFinder finder,
    IOptions<EmbeddingsOptions> options) : ICommandHandler<SearchTasksCommand, FoundTasksDto>
{
    public async Task<Result<FoundTasksDto>> Handle(SearchTasksCommand command, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return SearchErrors.TurnedOff;
        }

        if (command.ProjectId is { } asked
            && !await db.Projects.IgnoreQueryFilters().AnyAsync(project => project.Id == asked, ct))
        {
            return ProjectErrors.NotFound;
        }

        var found = await finder.FindAsync(
            new SearchCriteria(
                command.Question,
                command.ProjectId,
                command.AssigneeId,
                command.From,
                command.To,
                command.Date,
                command.IncludeArchived,
                command.Limit),
            ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        return new FoundTasksDto(
            [
                .. found.Value.Tasks.Select(task => new FoundTaskDto(
                    task.Id,
                    task.Key,
                    task.Title,
                    task.ProjectId,
                    task.ProjectKey,
                    task.ProjectName,
                    task.Archived,
                    task.Distance,
                    FoundInDto.From(task.FoundIn))),
            ],
            found.Value.Tokens);
    }
}
