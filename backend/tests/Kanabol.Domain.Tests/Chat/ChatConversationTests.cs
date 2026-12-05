using Kanabol.Domain.Chat;

namespace Kanabol.Domain.Tests.Chat;

/// <summary>
/// SPEC section 23.1: a conversation starts with its first question, which gives its title, keeps its questions in
/// the order they were asked and knows when the last one was.
/// </summary>
public sealed class ChatConversationTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid _owner = Guid.CreateVersion7();

    [Fact]
    public void New_StartsWithItsFirstQuestion_WhichGivesTheTitleAndTheMoments()
    {
        var first = ChatQuestionTests.Asked(question: "Câte task-uri are echipa de suport?", at: _now);

        var conversation = new ChatConversation(_owner, first);

        conversation.Should().BeEquivalentTo(new
        {
            UserId = _owner,
            Title = "Câte task-uri are echipa de suport?",
            StartedAt = _now,
            LastAskedAt = _now,
        });
        conversation.Questions.Should().Equal(first);
    }

    [Fact]
    public void Add_KeepsTheQuestionsInOrder_AndMovesTheLastMoment_ButNotTheTitle()
    {
        var first = ChatQuestionTests.Asked(question: "Prima", at: _now);
        var second = ChatQuestionTests.Asked(question: "A doua", at: _now.AddMinutes(5));
        var conversation = new ChatConversation(_owner, first);

        conversation.Add(second);

        conversation.Questions.Should().Equal(first, second);
        conversation.Should().BeEquivalentTo(new { Title = "Prima", StartedAt = _now, LastAskedAt = _now.AddMinutes(5) });
    }

    // Two requests can end out of order; the last moment is the latest question, not the last one added.
    [Fact]
    public void Add_OfAnEarlierQuestion_LeavesTheLastMomentAlone()
    {
        var conversation = new ChatConversation(_owner, ChatQuestionTests.Asked(at: _now.AddMinutes(5)));

        conversation.Add(ChatQuestionTests.Asked(at: _now));

        conversation.LastAskedAt.Should().Be(_now.AddMinutes(5));
    }

    // SPEC section 25.4: the model is chosen before the first question and kept.
    [Fact]
    public void New_TakesTheModelOfItsFirstQuestion()
    {
        var conversation = new ChatConversation(_owner, ChatQuestionTests.Asked(model: "claude-haiku-5-5"));

        conversation.Model.Should().Be("claude-haiku-5-5");
    }

    [Fact]
    public void Add_OfAQuestionOnAnotherModel_IsRefused()
    {
        var conversation = new ChatConversation(_owner, ChatQuestionTests.Asked(model: "claude-haiku-5-5"));

        var adding = () => conversation.Add(ChatQuestionTests.Asked(model: "claude-sonnet-5-5"));

        adding.Should().Throw<InvalidOperationException>();
        conversation.Questions.Should().ContainSingle();
    }

    // One whose model left the list takes the default; its earlier questions keep theirs.
    [Fact]
    public void MoveTo_ThenAdd_GoesOnOnTheNewModel_AndTheEarlierQuestionKeepsItsOwn()
    {
        var first = ChatQuestionTests.Asked(model: "claude-opus-5-5", at: _now);
        var conversation = new ChatConversation(_owner, first);

        conversation.MoveTo("claude-sonnet-5-5");
        conversation.Add(ChatQuestionTests.Asked(model: "claude-sonnet-5-5", at: _now.AddMinutes(1)));

        conversation.Model.Should().Be("claude-sonnet-5-5");
        conversation.Questions.Select(question => question.Model).Should().Equal("claude-opus-5-5", "claude-sonnet-5-5");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void MoveTo_WithoutAModel_IsRefused(string model)
    {
        var moving = () => new ChatConversation(_owner, ChatQuestionTests.Asked()).MoveTo(model);

        moving.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TitleOf_AQuestionOnSeveralLines_IsOneLine()
    {
        ChatConversation.TitleOf("  Ce s-a lucrat\n\nla   facturare?\t ").Should().Be("Ce s-a lucrat la facturare?");
    }

    [Fact]
    public void TitleOf_AQuestionAsLongAsATitle_IsTheWholeQuestion()
    {
        var question = new string('a', ChatConversation.MaxTitleLength);

        ChatConversation.TitleOf(question).Should().Be(question);
    }

    [Fact]
    public void TitleOf_ALongerQuestion_IsCutAtTheLastWholeWord_WithAnEllipsis()
    {
        var words = string.Join(' ', Enumerable.Repeat("cuvânt", 20));

        var title = ChatConversation.TitleOf(words);

        title.Should().HaveLength(77).And.EndWith("cuvânt…");
        title.Length.Should().BeLessThanOrEqualTo(ChatConversation.MaxTitleLength);
    }

    [Fact]
    public void TitleOf_AQuestionWithOneWordLongerThanATitle_IsCutAtTheLength()
    {
        var title = ChatConversation.TitleOf(new string('a', 200));

        title.Should().Be(new string('a', ChatConversation.MaxTitleLength - 1) + "…");
    }

    [Fact]
    public void TitleOf_AQuestionWithASpaceRightAtTheCut_KeepsTheWordBeforeIt()
    {
        var question = new string('a', ChatConversation.MaxTitleLength - 1) + " b";

        ChatConversation.TitleOf(question).Should().Be(new string('a', ChatConversation.MaxTitleLength - 1) + "…");
    }
}
