using System.Text.Json.Serialization;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Features.Search;

namespace Kanabol.Application.Features.Chat.Commands.AskChat;

/// <summary>
/// One question, one answer, with no history (SPEC section 20.1): the chat model writes the answer only from what
/// its tools give back. IncludeArchived is the person's choice, applied to every search of the question. A
/// command, not a query: each call to a model is recorded.
/// </summary>
public sealed record AskChatCommand(string Question, bool IncludeArchived = false) : ICommand<ChatAnswerDto>
{
    public const int MaxQuestionLength = 1000;
}

/// <summary>
/// The answer (SPEC section 20.4): the text, how it ended, the tasks it leans on, the searches it made, with the
/// filters each ran with, and the tokens used.
/// </summary>
public sealed record ChatAnswerDto(
    string Text,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChatOutcome>))] ChatOutcome Outcome,
    IReadOnlyList<ChatSourceDto> Sources,
    IReadOnlyList<ChatSearchDto> Searches,
    ChatTokensDto Tokens);

/// <summary>How the answer ended.</summary>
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
}

/// <summary>
/// A task the answer names and a search of this question gave back: the application sets the sources, not the
/// model, so a key the model only wrote is never one.
/// </summary>
public sealed record ChatSourceDto(Guid Id, string Key, string Title, Guid ProjectId, string ProjectKey, string ProjectName, bool Archived);

/// <summary>One search the model asked for, with the filters it ran with; the period is whole days, on the date Date names.</summary>
public sealed record ChatSearchDto(
    string Query,
    string? Project,
    string? Person,
    DateOnly? From,
    DateOnly? To,
    [property: JsonConverter(typeof(JsonStringEnumConverter<SearchDate>))] SearchDate Date,
    bool IncludeArchived,
    int Found);

/// <summary>The tokens of the question: the searches' texts, and what the chat model read and wrote over all its rounds.</summary>
public sealed record ChatTokensDto(int Search, int Input, int Output);
