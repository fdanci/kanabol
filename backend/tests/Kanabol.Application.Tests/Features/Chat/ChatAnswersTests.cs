using Kanabol.Application.Features.Chat;

namespace Kanabol.Application.Tests.Features.Chat;

/// <summary>
/// SPEC sections 28.3 and 28.4: the answers flowing now, each with its own id and stop, stopped only by their asker,
/// and gone once they end.
/// </summary>
public sealed class ChatAnswersTests
{
    private static readonly Guid _asker = Guid.CreateVersion7();
    private static readonly Guid _someoneElse = Guid.CreateVersion7();

    [Fact]
    public void Start_GivesEachAnswerItsOwnId_AndAStopNotYetAsked()
    {
        var answers = new ChatAnswers();

        var first = answers.Start(_asker);
        var second = answers.Start(_asker);

        first.Id.Should().NotBe(second.Id);
        first.Stop.IsCancellationRequested.Should().BeFalse();
        answers.Count.Should().Be(2);
    }

    [Fact]
    public void Stop_StopsTheAskersOwnAnswer_AndOnlyThatOne()
    {
        var answers = new ChatAnswers();
        var stopped = answers.Start(_asker);
        var other = answers.Start(_asker);

        answers.Stop(_asker, stopped.Id).Should().BeTrue();

        stopped.Stop.IsCancellationRequested.Should().BeTrue();
        other.Stop.IsCancellationRequested.Should().BeFalse();
    }

    [Fact]
    public void Stop_OfSomeoneElsesAnswer_StopsNothing()
    {
        var answers = new ChatAnswers();
        var theirs = answers.Start(_asker);

        answers.Stop(_someoneElse, theirs.Id).Should().BeFalse();

        theirs.Stop.IsCancellationRequested.Should().BeFalse();
    }

    [Fact]
    public void Stop_AfterTheEnd_OrOfAnAnswerThatNeverWas_StopsNothing()
    {
        var answers = new ChatAnswers();
        var ended = answers.Start(_asker);

        answers.End(ended.Id);

        answers.Stop(_asker, ended.Id).Should().BeFalse();
        answers.Stop(_asker, Guid.CreateVersion7()).Should().BeFalse();
        answers.Count.Should().Be(0);
        answers.Invoking(all => all.End(ended.Id)).Should().NotThrow("an answer ends once, however it ended");
    }
}
