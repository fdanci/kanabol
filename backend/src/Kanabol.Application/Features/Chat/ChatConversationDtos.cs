using System.Text.Json.Serialization;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Domain.Chat;

namespace Kanabol.Application.Features.Chat;

/// <summary>A conversation in the list of its owner's (SPEC section 23.1): no question's text but the title.</summary>
public sealed record ChatConversationSummaryDto(Guid Id, string Title, DateTimeOffset StartedAt, DateTimeOffset LastAskedAt, int QuestionCount);

/// <summary>
/// A conversation with its questions, in the order they were asked (SPEC section 23.1), and the model its next
/// question goes to (section 25.4), empty on one from before group 33.
/// </summary>
public sealed record ChatConversationDto(
    Guid Id,
    string Title,
    DateTimeOffset StartedAt,
    DateTimeOffset LastAskedAt,
    IReadOnlyList<ChatQuestionDto> Questions,
    ChatModelDto? Model);

/// <summary>
/// A saved question with what its asker got back, as the answer gave it (SPEC sections 20.4 and 23.1): the text,
/// how it ended, the sources, the searches, the figures and the tokens, with the names, and the model it was asked on
/// (section 25.4), empty on one from before group 33.
/// </summary>
public sealed record ChatQuestionDto(
    Guid Id,
    string Question,
    bool IncludeArchived,
    string Text,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChatOutcome>))] ChatOutcome Outcome,
    IReadOnlyList<ChatSourceDto> Sources,
    IReadOnlyList<ChatSearchDto> Searches,
    IReadOnlyList<ChatFiguresDto> Figures,
    ChatTokensDto Tokens,
    DateTimeOffset AskedAt,
    ChatModelDto? Model)
{
    public static ChatQuestionDto From(ChatQuestion question, ChatOptions options) =>
        new(
            question.Id,
            question.Question,
            question.IncludeArchived,
            question.Answer,
            question.Outcome,
            SavedLists.Read<ChatSourceDto>(question.Sources),
            SavedLists.Read<ChatSearchDto>(question.Searches),
            SavedLists.Read<ChatFiguresDto>(question.Figures),
            new ChatTokensDto(question.SearchTokens, question.InputTokens, question.OutputTokens),
            question.AskedAt,
            options.Describe(question.Model));
}
