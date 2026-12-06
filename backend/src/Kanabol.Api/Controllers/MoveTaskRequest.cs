namespace Kanabol.Api.Controllers;

/// <summary>
/// Without a position, or past the end, the task goes last in the column. The estimate counts only when the task
/// enters În lucru, the pause's reason when it enters În pauză, and the return's reason when it goes back before
/// În lucru from it or a column after it (SPEC section 4.4, group 32).
/// </summary>
public sealed record MoveTaskRequest(Guid ColumnId, int? Position, int? EstimatedMinutes, string? PauseReason, string? ReturnReason);
