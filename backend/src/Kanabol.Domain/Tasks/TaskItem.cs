using System.Globalization;
using Kanabol.Domain.Common;
using Kanabol.Domain.Projects;
using Kanabol.Domain.Settings;
using Kanabol.Domain.Tasks.Events;

namespace Kanabol.Domain.Tasks;

/// <summary>
/// A task of a project. Every change goes through a method that writes its own history entry and
/// raises a domain event (SPEC section 5.1), so the history never depends on the handler. A change
/// to the value the task already has writes nothing.
/// </summary>
public sealed class TaskItem : AuditableEntity, IArchivable
{
    public const int MaxTitleLength = 300;

    /// <summary>Markdown for a task, not a document: about ten pages of text.</summary>
    public const int MaxDescriptionLength = 20_000;

    /// <summary>An estimate goes from a quarter of an hour to 1,000 hours, in whole minutes (SPEC section 4.4).</summary>
    public const int MinEstimateMinutes = 15;

    public const int MaxEstimateMinutes = 60_000;

    /// <summary>A pause's reason is one line of 1 to 500 characters, its spaces at the ends trimmed (SPEC section 4.4).</summary>
    public const int MaxPauseReasonLength = 500;

    /// <summary>A return's reason is one line of 1 to 500 characters too, as a pause's (group 32).</summary>
    public const int MaxReturnReasonLength = 500;

    private readonly List<Comment> _comments = [];
    private readonly List<Attachment> _attachments = [];
    private readonly List<TaskHistoryEntry> _history = [];
    private readonly List<TaskAssignee> _assignees = [];

    private TaskItem(Project project, BoardColumn column, string title, string? description, TaskPriority priority, int position)
    {
        ProjectId = project.Id;
        ColumnId = column.Id;
        Title = NormalizeTitle(title);
        Description = NormalizeDescription(description);
        Priority = priority;
        Position = position;
    }

    private TaskItem()
    {
    }

    public Guid ProjectId { get; private set; }

    /// <summary>Unique in the project, from its counter, and kept after archiving: KAN-123 is TaskKey.Format("KAN", 123).</summary>
    public int Number { get; private set; }

    public Guid ColumnId { get; private set; }

    public string Title { get; private set; } = null!;

    /// <summary>Basic markdown, as written. The client renders it through a sanitizer (SPEC section 16).</summary>
    public string? Description { get; private set; }

    public TaskPriority Priority { get; private set; }

    public DateTimeOffset? DueDate { get; private set; }

    public int Position { get; private set; }

    /// <summary>When the task last entered Gata, the Done column, and null while it's outside it.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    public Guid? ArchivedById { get; private set; }

    /// <summary>How long the work should take, in minutes; asked for when the task first enters În lucru.</summary>
    public int? EstimatedMinutes { get; private set; }

    /// <summary>Why the task is in În pauză, kept while it stays there, archived or not; none elsewhere.</summary>
    public string? PauseReason { get; private set; }

    /// <summary>
    /// Why the task went back before În lucru from it or a column after it (group 32), kept while it stays in the
    /// column it went back to, archived or not; none elsewhere.
    /// </summary>
    public string? ReturnReason { get; private set; }

    /// <summary>The schedule's seconds of the intervals the task spent in În lucru, closed ones only (SPEC section 4.4).</summary>
    public int WorkedSeconds { get; private set; }

    /// <summary>When the open interval began: the task is in În lucru and not archived. None otherwise.</summary>
    public DateTimeOffset? WorkStartedAt { get; private set; }

    public bool IsWorking => WorkStartedAt is not null;

    public IReadOnlyCollection<Comment> Comments => _comments;

    public IReadOnlyCollection<Attachment> Attachments => _attachments;

    public IReadOnlyCollection<TaskHistoryEntry> History => _history;

    /// <summary>Any number of the project's members, each once (SPEC section 5.1).</summary>
    public IReadOnlyCollection<TaskAssignee> Assignees => _assignees;

    /// <summary>
    /// A new task in an open project, with the number the database took from the project's counter
    /// (ITaskNumbers). One created straight into Gata is completed at once, and one created for
    /// people is assigned to them, which they hear of like any assignment (SPEC section 4.3). Whether they
    /// are active members is the handler's to check first. An estimate given here writes no history, as
    /// nothing of a creation does.
    /// </summary>
    public static TaskItem Create(
        Project project,
        BoardColumn column,
        int number,
        string title,
        string? description,
        TaskPriority priority,
        int position,
        IReadOnlyCollection<Guid> assigneeIds,
        DateTimeOffset? dueDate,
        Guid createdById,
        DateTimeOffset now,
        int? estimatedMinutes = null)
    {
        if (project.ArchivedAt is not null)
        {
            throw new InvalidOperationException("An archived project takes no new tasks.");
        }

        if (column.ProjectId != project.Id)
        {
            throw new ArgumentException("A task starts in a column of its own project.", nameof(column));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        EnsureEachOnce(assigneeIds);
        EnsureAnEstimate(estimatedMinutes);

        var task = new TaskItem(project, column, title, description, priority, position)
        {
            Number = number,
            DueDate = dueDate?.ToUniversalTime(),
            CompletedAt = column.Kind == ColumnKind.Done ? now : null,
            EstimatedMinutes = estimatedMinutes,
        };
        task._assignees.AddRange(assigneeIds.Select(userId => new TaskAssignee(task.Id, userId, createdById, now)));
        task.Raise(new TaskCreatedEvent(task.Id, project.Id, task.Number, createdById));
        if (assigneeIds.Count > 0)
        {
            task.Raise(new TaskAssignedEvent(task.Id, project.Id, [.. assigneeIds], [], createdById));
        }

        return task;
    }

    public void Rename(string title, Guid changedById, DateTimeOffset now)
    {
        var normalized = NormalizeTitle(title);
        if (normalized == Title)
        {
            return;
        }

        Record(TaskHistoryFields.Title, Title, normalized, changedById, now);
        Title = normalized;
        Raise(new TaskUpdatedEvent(Id, ProjectId, TaskHistoryFields.Title, changedById));
    }

    public void ChangeDescription(string? description, Guid changedById, DateTimeOffset now)
    {
        var normalized = NormalizeDescription(description);
        if (normalized == Description)
        {
            return;
        }

        Record(TaskHistoryFields.Description, Description, normalized, changedById, now);
        Description = normalized;
        Raise(new TaskUpdatedEvent(Id, ProjectId, TaskHistoryFields.Description, changedById));
    }

    /// <summary>
    /// The whole list, which takes the place of the one before: an empty one leaves the task to nobody.
    /// Whoever stays keeps when they were assigned, and the change is one history entry, the old ids and
    /// the new ones (SPEC section 5.1). Whether the new ones are active members is the handler's to check.
    /// </summary>
    public void Assign(IReadOnlyCollection<Guid> assigneeIds, Guid changedById, DateTimeOffset now)
    {
        EnsureEachOnce(assigneeIds);
        var before = _assignees.Select(assignee => assignee.UserId).ToArray();
        Guid[] added = [.. assigneeIds.Where(userId => !before.Contains(userId))];
        Guid[] removed = [.. before.Where(userId => !assigneeIds.Contains(userId))];
        if (added.Length == 0 && removed.Length == 0)
        {
            return;
        }

        Record(TaskHistoryFields.Assignees, FormatIds(before), FormatIds(assigneeIds), changedById, now);
        _assignees.RemoveAll(assignee => removed.Contains(assignee.UserId));
        _assignees.AddRange(added.Select(userId => new TaskAssignee(Id, userId, changedById, now)));
        Raise(new TaskAssignedEvent(Id, ProjectId, added, removed, changedById));
    }

    public void SetPriority(TaskPriority priority, Guid changedById, DateTimeOffset now)
    {
        if (priority == Priority)
        {
            return;
        }

        Record(TaskHistoryFields.Priority, Priority.ToString(), priority.ToString(), changedById, now);
        Priority = priority;
        Raise(new TaskUpdatedEvent(Id, ProjectId, TaskHistoryFields.Priority, changedById));
    }

    /// <summary>The same moment in another offset is the same deadline: DateTimeOffset compares instants. Stored in UTC.</summary>
    public void SetDueDate(DateTimeOffset? dueDate, Guid changedById, DateTimeOffset now)
    {
        if (dueDate == DueDate)
        {
            return;
        }

        var utc = dueDate?.ToUniversalTime();
        Record(TaskHistoryFields.DueDate, Format(DueDate), Format(utc), changedById, now);
        DueDate = utc;
        Raise(new TaskUpdatedEvent(Id, ProjectId, TaskHistoryFields.DueDate, changedById));
    }

    /// <summary>
    /// Another estimate, or none (SPEC section 4.4): each change is an EstimatedMinutes entry, the minutes as
    /// text, and the board hears of it. Whether none is allowed, only before the task first entered În lucru,
    /// is the handler's to check, since it reads the history.
    /// </summary>
    public void SetEstimate(int? minutes, Guid changedById, DateTimeOffset now)
    {
        EnsureAnEstimate(minutes);
        if (minutes == EstimatedMinutes)
        {
            return;
        }

        Record(TaskHistoryFields.EstimatedMinutes, FormatMinutes(EstimatedMinutes), FormatMinutes(minutes), changedById, now);
        EstimatedMinutes = minutes;
        Raise(new TaskUpdatedEvent(Id, ProjectId, TaskHistoryFields.EstimatedMinutes, changedById));
    }

    /// <summary>Whether a text can be a pause's reason: one line of 1 to 500 characters once trimmed, without control characters.</summary>
    public static bool IsAPauseReason(string? reason) => IsOneLine(reason, MaxPauseReasonLength);

    /// <summary>Whether a text can be a return's reason, by the same rule as a pause's (group 32).</summary>
    public static bool IsAReturnReason(string? reason) => IsOneLine(reason, MaxReturnReasonLength);

    /// <summary>
    /// To a column of the same project, at a place in it. Entering Gata completes the task,
    /// leaving it clears that. Only a change of column goes in the history: a reorder in the same
    /// column isn't a change of state, and the reports read the columns (SPEC section 5.1.1). Entering
    /// În pauză takes a reason, which a PauseReason entry writes next to the move; leaving it forgets the
    /// reason without one (SPEC section 4.4). Going back before În lucru from it or a column after it takes a
    /// reason too, which a ReturnReason entry writes next to the move and which leaving that column forgets
    /// (group 32); whether a move goes back is the handler's to tell, since only the board's order says it,
    /// and a return's reason given to another column is taken as the return. Entering În lucru starts the worked
    /// time's counter, leaving it adds the schedule's seconds since then, which only the working hours can tell,
    /// so a task that leaves În lucru needs them; the counter writes no history.
    /// </summary>
    public void MoveTo(
        BoardColumn column,
        int position,
        Guid changedById,
        DateTimeOffset now,
        string? pauseReason = null,
        WorkingHours? hours = null,
        string? returnReason = null)
    {
        if (column.ProjectId != ProjectId)
        {
            throw new ArgumentException("A task moves only between the columns of its own project.", nameof(column));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(position);
        var pausing = column.Kind == ColumnKind.Paused && column.Id != ColumnId;
        if (pausing && !IsAPauseReason(pauseReason))
        {
            throw new ArgumentException("A task enters În pauză with a reason: one line of 1 to 500 characters.", nameof(pauseReason));
        }

        var returning = returnReason is not null && column.Id != ColumnId;
        if (returning && (pausing || !IsAReturnReason(returnReason)))
        {
            throw new ArgumentException("A task goes back before În lucru with a reason: one line of 1 to 500 characters.", nameof(returnReason));
        }

        if (column.Id != ColumnId && IsWorking)
        {
            ArgumentNullException.ThrowIfNull(hours);
        }

        if (column.Id == ColumnId && position == Position)
        {
            return;
        }

        var from = ColumnId;
        if (column.Id != from)
        {
            StopWorking(now, hours);
            Record(TaskHistoryFields.ColumnId, from.ToString(), column.Id.ToString(), changedById, now);
            ColumnId = column.Id;
            PauseReason = null;
            ReturnReason = null;
            if (column.Kind == ColumnKind.InProgress)
            {
                WorkStartedAt = now;
            }
        }

        if (pausing)
        {
            PauseReason = pauseReason!.Trim();
            Record(TaskHistoryFields.PauseReason, null, PauseReason, changedById, now);
        }

        if (returning)
        {
            ReturnReason = returnReason!.Trim();
            Record(TaskHistoryFields.ReturnReason, null, ReturnReason, changedById, now);
        }

        Position = position;
        CompletedAt = column.Kind == ColumnKind.Done ? CompletedAt ?? now : null;
        Raise(new TaskMovedEvent(Id, ProjectId, from, column.Id, position, changedById));
    }

    /// <summary>
    /// Another place in the same column, to keep the column's order without gaps around a move. It isn't
    /// a change of this task, so it writes no history and raises nothing: the moved task's event says it all.
    /// </summary>
    public void ShiftTo(int position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        Position = position;
    }

    /// <summary>
    /// A comment on an open task, which tells whoever follows the task (SPEC section 4.3). It isn't a change
    /// of the task: no history, and the task itself isn't saved again.
    /// </summary>
    public Comment AddComment(Guid authorId, string body)
    {
        if (ArchivedAt is not null)
        {
            throw new InvalidOperationException("An archived task takes no comments.");
        }

        var comment = new Comment(Id, authorId, body);
        _comments.Add(comment);
        Raise(new CommentAddedEvent(comment.Id, Id, ProjectId, authorId));
        return comment;
    }

    /// <summary>
    /// A file on an open task, already in IFileStorage under its key (SPEC section 10). The board hears of
    /// it, for the count on the card; it isn't in the history.
    /// </summary>
    public Attachment AddAttachment(string fileName, string contentType, long size, string storageKey, Guid uploadedById)
    {
        if (ArchivedAt is not null)
        {
            throw new InvalidOperationException("An archived task takes no attachments.");
        }

        var attachment = new Attachment(Id, fileName, contentType, size, storageKey, uploadedById);
        _attachments.Add(attachment);
        Raise(new AttachmentsChangedEvent(Id, ProjectId, uploadedById));
        return attachment;
    }

    /// <summary>
    /// Takes a file off an open task, whose row then goes; the file on disk is the handler's to delete. The
    /// attachment has to be loaded with the task, or nothing would be removed.
    /// </summary>
    public void RemoveAttachment(Attachment attachment, Guid removedById)
    {
        if (ArchivedAt is not null)
        {
            throw new InvalidOperationException("An archived task keeps its attachments.");
        }

        if (attachment.TaskId != Id || !_attachments.Remove(attachment))
        {
            throw new ArgumentException("Only an attachment of this task, loaded with it, can be removed.", nameof(attachment));
        }

        Raise(new AttachmentsChangedEvent(Id, ProjectId, removedById));
    }

    /// <summary>The worked seconds with the open interval counted up to now, as the task's DTOs give them.</summary>
    public long WorkedSecondsAt(DateTimeOffset now, WorkingHours hours) =>
        WorkedSeconds + (WorkStartedAt is { } started ? hours.Between(started, now) : 0);

    /// <summary>Archiving twice keeps the first time, and who did it. A task in În lucru stops working, so it needs the hours.</summary>
    public void Archive(Guid archivedById, DateTimeOffset now, WorkingHours? hours = null)
    {
        if (ArchivedAt is not null)
        {
            return;
        }

        if (IsWorking)
        {
            ArgumentNullException.ThrowIfNull(hours);
        }

        StopWorking(now, hours);

        Record(TaskHistoryFields.ArchivedAt, null, Format(now), archivedById, now);
        ArchivedAt = now;
        ArchivedById = archivedById;
        Raise(new TaskArchivedEvent(Id, ProjectId, archivedById));
    }

    /// <summary>
    /// Back in its column, with its estimate, worked time and pause's or return's reason. Given its column, and that column
    /// is În lucru, the counter starts again (SPEC section 4.4, "Coloana Arhivate").
    /// </summary>
    public void Restore(Guid restoredById, DateTimeOffset now, BoardColumn? column = null)
    {
        if (ArchivedAt is null)
        {
            return;
        }

        if (column is not null && column.Id != ColumnId)
        {
            throw new ArgumentException("A task comes back to its own column.", nameof(column));
        }

        if (column?.Kind == ColumnKind.InProgress)
        {
            WorkStartedAt = now;
        }

        Record(TaskHistoryFields.ArchivedAt, Format(ArchivedAt), null, restoredById, now);
        ArchivedAt = null;
        ArchivedById = null;
        Raise(new TaskRestoredEvent(Id, ProjectId, restoredById));
    }

    private void StopWorking(DateTimeOffset now, WorkingHours? hours)
    {
        if (WorkStartedAt is { } started && hours is not null)
        {
            WorkedSeconds = checked(WorkedSeconds + (int)hours.Between(started, now));
            WorkStartedAt = null;
        }
    }

    private static bool IsOneLine(string? reason, int maxLength) =>
        reason?.Trim() is { Length: > 0 } trimmed && trimmed.Length <= maxLength && !trimmed.Any(char.IsControl);

    private static string NormalizeTitle(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return title.Trim();
    }

    // Leading spaces mean something in markdown, such as a code block, so only the blank end goes.
    private static string? NormalizeDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.TrimEnd();

    /// <summary>
    /// To the microsecond, as PostgreSQL keeps a timestamptz: a value read back, such as the moment a restore
    /// undoes, writes the same text as the change that set it.
    /// </summary>
    private static string? Format(DateTimeOffset? moment) =>
        moment is { } value ? value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMicrosecond)).ToString("O", CultureInfo.InvariantCulture) : null;

    /// <summary>Sorted as text and separated by commas, and empty for nobody, so a list reads the same however it was given.</summary>
    private static string FormatIds(IEnumerable<Guid> ids) =>
        string.Join(',', ids.Select(id => id.ToString()).Order(StringComparer.Ordinal));

    private static void EnsureAnEstimate(int? minutes)
    {
        if (minutes is { } value)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, MinEstimateMinutes, nameof(minutes));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxEstimateMinutes, nameof(minutes));
        }
    }

    private static string? FormatMinutes(int? minutes) => minutes?.ToString(CultureInfo.InvariantCulture);

    private static void EnsureEachOnce(IReadOnlyCollection<Guid> assigneeIds)
    {
        ArgumentNullException.ThrowIfNull(assigneeIds);
        if (assigneeIds.Distinct().Count() != assigneeIds.Count)
        {
            throw new ArgumentException("A task has each assignee once.", nameof(assigneeIds));
        }
    }

    private void Record(string field, string? oldValue, string? newValue, Guid changedById, DateTimeOffset now) =>
        _history.Add(new TaskHistoryEntry(Id, field, oldValue, newValue, changedById, now));
}
