namespace Kanabol.Application.Features.Tasks;

/// <summary>A task found by its key: where it is, and whether it or its project is archived.</summary>
public sealed record KeyedTask(Guid Id, Guid ProjectId, string ProjectKey, bool Archived, bool ProjectArchived);
