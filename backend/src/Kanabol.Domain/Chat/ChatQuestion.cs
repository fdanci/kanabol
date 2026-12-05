using System.Text.Json;
using Kanabol.Domain.Common;

namespace Kanabol.Domain.Chat;

/// <summary>
/// One question of a conversation, saved with what its asker got back (SPEC section 23.1): the answer's text, how
/// it ended, the sources, the searches and the figures, with the real names, then the tokens and the cost. Only a
/// question that got an answer is saved, however it ended. The sources, searches and figures are kept as the JSON
/// the answer gave, so an old question reads the same after its tasks changed; the domain checks only that each
/// is a list. It comes through ChatConversation, which it belongs to and goes with.
/// </summary>
public sealed class ChatQuestion : Entity
{
    /// <summary>As long as a question to the chat may be.</summary>
    public const int MaxQuestionLength = 1000;

    public ChatQuestion(
        string question,
        bool includeArchived,
        string answer,
        ChatOutcome outcome,
        string sources,
        string searches,
        string figures,
        int searchTokens,
        int inputTokens,
        int outputTokens,
        decimal costUsd,
        DateTimeOffset askedAt,
        string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(question.Length, MaxQuestionLength, nameof(question));
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentOutOfRangeException.ThrowIfNegative(searchTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(costUsd);

        Question = question;
        IncludeArchived = includeArchived;
        Answer = answer;
        Outcome = outcome;
        Sources = AList(sources, nameof(sources));
        Searches = AList(searches, nameof(searches));
        Figures = AList(figures, nameof(figures));
        SearchTokens = searchTokens;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        CostUsd = costUsd;
        AskedAt = askedAt;
        Model = model;
    }

    private ChatQuestion()
    {
    }

    public Guid ConversationId { get; private set; }

    public string Question { get; private set; } = null!;

    /// <summary>The asker's choice for the archived tasks, applied to every search of the question.</summary>
    public bool IncludeArchived { get; private set; }

    /// <summary>Empty when the answer has no text: a round limit or a refusal.</summary>
    public string Answer { get; private set; } = null!;

    public ChatOutcome Outcome { get; private set; }

    /// <summary>The tasks the answer leans on, as a JSON list.</summary>
    public string Sources { get; private set; } = null!;

    /// <summary>The searches the model made, with their filters, as a JSON list.</summary>
    public string Searches { get; private set; } = null!;

    /// <summary>The figures the model got, with their filters, as a JSON list.</summary>
    public string Figures { get; private set; } = null!;

    public int SearchTokens { get; private set; }

    public int InputTokens { get; private set; }

    public int OutputTokens { get; private set; }

    /// <summary>
    /// What the question cost in dollars (SPEC section 23.2): the sum of the calls it made, to the chat model and for
    /// its searches, each at the price it was written with. Empty on a question saved before the prices.
    /// </summary>
    public decimal? CostUsd { get; private set; }

    public DateTimeOffset AskedAt { get; private set; }

    /// <summary>
    /// The id of the chat model the question was asked on, from Chat:Models (SPEC section 25.4), which "Cum a căutat"
    /// shows. Empty on a question saved before group 33.
    /// </summary>
    public string? Model { get; private set; }

    private static string AList(string json, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json, name);
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                return json;
            }
        }
        catch (JsonException)
        {
            // Said below, as for any value that isn't a list.
        }

        throw new ArgumentException("It has to be a JSON list.", name);
    }
}
