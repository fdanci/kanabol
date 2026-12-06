using Kanabol.Application.Abstractions.Messaging;

namespace Kanabol.Application.Features.Tasks.Commands.MoveTask;

/// <summary>
/// To a place in a column of the task's project, from 0. Without one, or past the end, it goes last. A task in
/// În lucru or after it goes back before it only with a reason (SPEC section 4.4, group 32).
/// </summary>
/// <remarks>
/// EstimatedMinutes counts only when the task enters În lucru: needed then for one without an estimate, replacing
/// it for one with. PauseReason counts only when it enters În pauză, which always asks for one, and ReturnReason only
/// when it goes back before În lucru from it or a column after it, which always asks for one too.
/// </remarks>
public sealed record MoveTaskCommand(Guid TaskId, Guid ColumnId, int? Position, int? EstimatedMinutes = null, string? PauseReason = null, string? ReturnReason = null) : ICommand<TaskItemDto>;
