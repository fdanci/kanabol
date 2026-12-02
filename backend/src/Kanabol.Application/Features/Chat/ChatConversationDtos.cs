using System.Text.Json.Serialization;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Domain.Chat;

namespace Kanabol.Application.Features.Chat;

/// <summary>A conversation in the list of its owner's (SPEC section 23.1): no question's text but the title.</summary>
public sealed record ChatConversationSummaryDto(Guid Id, string Title, DateTimeOffset StartedAt, DateTimeOffset LastAskedAt, int QuestionCount);

/// <summary>A conversation with its questions, in the order they were asked (SPEC section 23.1).</summary>
public sealed record ChatConversationDto(
    Guid Id,
    string Title,
    DateTimeOffset StartedAt,
    DateTimeOffset LastAskedAt,
    IReadOnlyList<ChatQuestionDto> Questions);

/// <summary>
/// A saved question with what its asker got back, as the answer gave it (SPEC sections 20.4 and 23.1): the text,
/// how it ended, the sources, the searches, the figures and the tokens, with the names.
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
    DateTimeOffset AskedAt)
{
    public static ChatQuestionDto From(ChatQuestion question) =>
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
            question.AskedAt);
}
