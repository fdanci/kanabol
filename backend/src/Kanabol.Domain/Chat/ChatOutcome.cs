namespace Kanabol.Domain.Chat;

/// <summary>How an answer of the chat ended (SPEC section 20.4). A saved question keeps it (SPEC section 23.1).</summary>
public enum ChatOutcome
{
    /// <summary>The model wrote a whole answer.</summary>
    Answered,

    /// <summary>The model reached Chat:MaxAnswerTokens, so the text is only the start of the answer.</summary>
    CutShort,

    /// <summary>The model kept asking for tools past Chat:MaxToolRounds, so there is no answer, only the searches.</summary>
    RoundLimit,

    /// <summary>The provider declined the question, so there is no answer.</summary>
    Refused,

    /// <summary>The asker stopped the answer as it flowed (SPEC section 28.3): the text is what came until then, maybe none.</summary>
    Stopped,
}
