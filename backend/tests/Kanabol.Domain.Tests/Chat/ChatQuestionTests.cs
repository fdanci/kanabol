using Kanabol.Domain.Chat;

namespace Kanabol.Domain.Tests.Chat;

/// <summary>
/// SPEC section 23.1: a saved question keeps what its asker got back, the sources, searches and figures as the JSON
/// lists the answer gave, the tokens and, from section 23.2, what the question cost.
/// </summary>
public sealed class ChatQuestionTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void New_KeepsEverythingTheAnswerGave()
    {
        var question = new ChatQuestion(
            "Ce probleme au fost la plăți?", true, "La plăți e FAC-3.", ChatOutcome.Answered,
            """[{"key":"FAC-3"}]""", """[{"query":"plăți","found":1}]""", "[]", 12, 3401, 120, 0.0160043m, _now, "claude-sonnet-5-5");

        question.Should().BeEquivalentTo(new
        {
            Question = "Ce probleme au fost la plăți?",
            IncludeArchived = true,
            Answer = "La plăți e FAC-3.",
            Outcome = ChatOutcome.Answered,
            Sources = """[{"key":"FAC-3"}]""",
            Searches = """[{"query":"plăți","found":1}]""",
            Figures = "[]",
            SearchTokens = 12,
            InputTokens = 3401,
            OutputTokens = 120,
            CostUsd = 0.0160043m,
            AskedAt = _now,
            Model = "claude-sonnet-5-5",
        });
    }

    // SPEC section 25.4: every question saved from group 33 on knows the model it was asked on.
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void New_WithoutAModel_IsRefused(string model)
    {
        var making = () => Asked(model: model);

        making.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("model");
    }

    [Fact]
    public void New_WithANegativeCost_IsRefused()
    {
        var making = () => new ChatQuestion("Întrebare", false, "Răspuns", ChatOutcome.Answered, "[]", "[]", "[]", 0, 0, 0, -0.000001m, _now, "claude-sonnet-5-5");

        making.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("costUsd");
    }

    // A model that answered without tokens cost nothing, and that is a cost too.
    [Fact]
    public void New_ThatCostNothing_IsAccepted()
    {
        var question = Asked();

        question.CostUsd.Should().Be(0m);
    }

    // A round limit or a refusal has no text (SPEC section 20.4), and is still saved.
    [Theory]
    [InlineData(ChatOutcome.RoundLimit)]
    [InlineData(ChatOutcome.Refused)]
    public void New_WithoutAText_IsAccepted(ChatOutcome outcome)
    {
        var question = Asked(answer: "", outcome: outcome);

        question.Answer.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void New_WithoutAQuestion_IsRefused(string text)
    {
        var making = () => Asked(question: text);

        making.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void New_WithAQuestionLongerThanTheChatTakes_IsRefused()
    {
        var making = () => Asked(question: new string('a', ChatQuestion.MaxQuestionLength + 1));

        making.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void New_WithAQuestionAsLongAsTheChatTakes_IsAccepted()
    {
        var question = Asked(question: new string('a', ChatQuestion.MaxQuestionLength));

        question.Question.Should().HaveLength(ChatQuestion.MaxQuestionLength);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nu e JSON")]
    [InlineData("""{"key":"FAC-3"}""")]
    [InlineData("null")]
    [InlineData("[{")]
    public void New_WithSourcesThatArentAJsonList_IsRefused(string sources)
    {
        var making = () => Asked(sources: sources);

        making.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("sources");
    }

    [Fact]
    public void New_WithSearchesOrFiguresThatArentAJsonList_NamesWhich()
    {
        var searches = () => Asked(searches: "{}");
        var figures = () => Asked(figures: "{}");

        searches.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("searches");
        figures.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("figures");
    }

    [Theory]
    [InlineData(-1, 0, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(0, 0, -1)]
    public void New_WithNegativeTokens_IsRefused(int search, int input, int output)
    {
        var making = () => new ChatQuestion("Întrebare", false, "Răspuns", ChatOutcome.Answered, "[]", "[]", "[]", search, input, output, 0m, _now, "claude-sonnet-5-5");

        making.Should().Throw<ArgumentOutOfRangeException>();
    }

    internal static ChatQuestion Asked(
        string question = "Întrebare",
        string answer = "Răspuns",
        ChatOutcome outcome = ChatOutcome.Answered,
        string sources = "[]",
        string searches = "[]",
        string figures = "[]",
        DateTimeOffset? at = null,
        string model = "claude-sonnet-5-5") =>
        new(question, false, answer, outcome, sources, searches, figures, 0, 0, 0, 0m, at ?? _now, model);
}
