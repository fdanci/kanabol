using Kanabol.Domain.Projects;
using Kanabol.Domain.Tasks;
using Kanabol.Domain.Tasks.Events;
using Kanabol.Tests.Shared.Builders;

namespace Kanabol.Domain.Tests.Tasks;

/// <summary>
/// The return's reason (SPEC section 4.4, group 32): a task that goes back before În lucru from it or a column
/// after it does so with a reason, which it keeps while it stays in that column and loses when it leaves; the
/// return writes a ReturnReason entry next to the move, the same moment and person, and the exit writes none.
/// Whether a move goes back is the handler's to tell, from the board, so here a return is a move given a reason.
/// </summary>
public sealed class TaskReturnTests
{
    private static readonly Guid _by = Guid.CreateVersion7();
    private static readonly DateTimeOffset _now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly Project _project = new ProjectBuilder().Build();

    private BoardColumn Kind(ColumnKind kind) => _project.Columns.Single(column => column.Kind == kind);

    /// <summary>A task in Gata, done, which doesn't work, so its moves need no working hours.</summary>
    private TaskItem ADoneTask()
    {
        var task = new TaskItemBuilder().InProject(_project).Build();
        task.MoveTo(Kind(ColumnKind.Done), 0, _by, _now.AddHours(-1));
        task.ClearDomainEvents();
        return task;
    }

    [Fact]
    public void MoveTo_BackWithAReason_KeepsItTrimmedWritesItNextToTheMoveAndOpensTheTask()
    {
        var task = ADoneTask();

        task.MoveTo(Kind(ColumnKind.Backlog), 0, _by, _now, returnReason: "  Clientul a schimbat cerința ");

        task.ReturnReason.Should().Be("Clientul a schimbat cerința");
        task.CompletedAt.Should().BeNull();
        task.History.Skip(1).Select(entry => (entry.Field, entry.OldValue, entry.NewValue, entry.ChangedById, entry.ChangedAt)).Should().Equal(
            (TaskHistoryFields.ColumnId, Kind(ColumnKind.Done).Id.ToString(), Kind(ColumnKind.Backlog).Id.ToString(), _by, _now),
            (TaskHistoryFields.ReturnReason, null, "Clientul a schimbat cerința", _by, _now));
        task.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TaskMovedEvent>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pe două\nrânduri")]
    public void MoveTo_BackWithAWrongReason_ThrowsAndChangesNothing(string reason)
    {
        var task = ADoneTask();

        var move = () => task.MoveTo(Kind(ColumnKind.Backlog), 0, _by, _now, returnReason: reason);

        move.Should().Throw<ArgumentException>();
        task.ColumnId.Should().Be(Kind(ColumnKind.Done).Id);
        task.ReturnReason.Should().BeNull();
        task.History.Should().ContainSingle();
    }

    // În pauză is after În lucru, so entering it is never a return: both reasons at once are a mistake.
    [Fact]
    public void MoveTo_IntoPausedWithAReturnReason_Throws()
    {
        var task = ADoneTask();

        var move = () => task.MoveTo(Kind(ColumnKind.Paused), 0, _by, _now, "Aștept", returnReason: "Înapoi");

        move.Should().Throw<ArgumentException>();
        task.ColumnId.Should().Be(Kind(ColumnKind.Done).Id);
    }

    [Fact]
    public void MoveTo_OutOfTheColumnItWentBackTo_ForgetsTheReasonWithoutAnEntry()
    {
        var task = ADoneTask();
        task.MoveTo(Kind(ColumnKind.Backlog), 0, _by, _now, returnReason: "Mai târziu");

        task.MoveTo(Kind(ColumnKind.Done), 0, _by, _now.AddHours(1));

        task.ReturnReason.Should().BeNull();
        task.History.Should().HaveCount(4).And.ContainSingle(entry => entry.Field == TaskHistoryFields.ReturnReason);
    }

    [Fact]
    public void MoveTo_WithinTheColumnItWentBackTo_KeepsTheReasonAndAsksForNone()
    {
        var task = ADoneTask();
        task.MoveTo(Kind(ColumnKind.Backlog), 0, _by, _now, returnReason: "Mai târziu");

        task.MoveTo(Kind(ColumnKind.Backlog), 3, _by, _now.AddHours(1));

        task.ReturnReason.Should().Be("Mai târziu");
        task.Position.Should().Be(3);
        task.History.Should().HaveCount(3);
    }

    // Archived and restored, a task that went back keeps its reason, as a paused one keeps its own.
    [Fact]
    public void ArchiveAndRestore_KeepTheReason()
    {
        var task = ADoneTask();
        task.MoveTo(Kind(ColumnKind.Backlog), 0, _by, _now, returnReason: "Mai târziu");

        task.Archive(_by, _now.AddHours(1));
        task.Restore(_by, _now.AddHours(2));

        task.ReturnReason.Should().Be("Mai târziu");
    }

    [Fact]
    public void IsAReturnReason_FollowsThePauseReasonsRule()
    {
        TaskItem.IsAReturnReason("Mai târziu").Should().BeTrue();
        TaskItem.IsAReturnReason("  " + new string('a', 500) + "  ").Should().BeTrue();
        TaskItem.IsAReturnReason(new string('a', 501)).Should().BeFalse();
        TaskItem.IsAReturnReason(null).Should().BeFalse();
        TaskItem.IsAReturnReason("cu\ttab").Should().BeFalse();
    }
}
