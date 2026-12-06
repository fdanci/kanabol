namespace Kanabol.Domain.Tasks;

/// <summary>
/// What a history entry says changed: the name of the property, so the reports find the moves between
/// columns under ColumnId (SPEC section 5.1.1).
/// </summary>
public static class TaskHistoryFields
{
    public const string Title = nameof(TaskItem.Title);
    public const string Description = nameof(TaskItem.Description);
    public const string Assignees = nameof(TaskItem.Assignees);
    public const string Priority = nameof(TaskItem.Priority);
    public const string DueDate = nameof(TaskItem.DueDate);
    public const string ColumnId = nameof(TaskItem.ColumnId);
    public const string ArchivedAt = nameof(TaskItem.ArchivedAt);

    /// <summary>The estimate's minutes, as text (group 22).</summary>
    public const string EstimatedMinutes = nameof(TaskItem.EstimatedMinutes);

    /// <summary>The reason a task entered În pauză with, written next to that move (group 22).</summary>
    public const string PauseReason = nameof(TaskItem.PauseReason);

    /// <summary>The reason a task went back before În lucru with, written next to that move (group 32).</summary>
    public const string ReturnReason = nameof(TaskItem.ReturnReason);
}
