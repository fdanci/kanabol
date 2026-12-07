using System.Text.Json.Serialization;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Features.Reports;
using Kanabol.Application.Features.Search;
using Kanabol.Domain.Chat;

namespace Kanabol.Application.Features.Chat.Commands.AskChat;

/// <summary>
/// One question, one answer, with no history (SPEC section 20.1): the chat model writes the answer only from what
/// its tools give back, even inside a conversation (SPEC section 23.1). IncludeArchived is the person's choice,
/// applied to every search of the question. ConversationId names one of the asker's conversations to add the
/// question to; without it, the question starts a new one. Model is the id of a model of Chat:Models for a new
/// conversation, for chat.choose_model; without it, the new conversation gets the default model, and a started one
/// keeps its own (SPEC section 25.4). A command, not a query: each call to a model is recorded, and the answered
/// question is saved. With a Listener the answer flows (SPEC section 28): the listener gets its text as the model
/// writes it, and the answer can be stopped.
/// </summary>
public sealed record AskChatCommand(string Question, bool IncludeArchived = false, Guid? ConversationId = null, string? Model = null)
    : ICommand<ChatAnswerDto>
{
    public const int MaxQuestionLength = ChatQuestion.MaxQuestionLength;

    /// <summary>Who reads the answer as it flows; without one, the answer comes whole, as before group 35.</summary>
    public IChatAnswerListener? Listener { get; init; }
}

/// <summary>
/// The answer (SPEC sections 20.4, 21.6 and 23.1): the text, how it ended, the tasks it leans on, the searches it
/// made and the figures it asked for, with the filters each ran with, the tokens used, the conversation the question
/// was saved in and the model it was asked on (section 25.4).
/// </summary>
public sealed record ChatAnswerDto(
    string Text,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChatOutcome>))] ChatOutcome Outcome,
    IReadOnlyList<ChatSourceDto> Sources,
    IReadOnlyList<ChatSearchDto> Searches,
    IReadOnlyList<ChatFiguresDto> Figures,
    ChatTokensDto Tokens,
    Guid ConversationId,
    ChatModelDto Model);

/// <summary>
/// A task the answer names and a tool of this question gave back: the application sets the sources, not the
/// model, so a key the model only wrote is never one. FoundIn is where the searches of the question found it, its
/// text nearest to them, null for its own title and description, for a task a search didn't give and for a
/// question saved before step 6 (SPEC section 26.6).
/// </summary>
public sealed record ChatSourceDto(
    Guid Id,
    string Key,
    string Title,
    Guid ProjectId,
    string ProjectKey,
    string ProjectName,
    bool Archived,
    FoundInDto? FoundIn = null);

/// <summary>
/// One search the model asked for, with the filters it ran with; the period is whole days, on the date Date names.
/// InComments and InFiles count the tasks found by a comment and by a file, 0 for a question saved before step 6.
/// </summary>
public sealed record ChatSearchDto(
    string Query,
    string? Project,
    string? Person,
    DateOnly? From,
    DateOnly? To,
    [property: JsonConverter(typeof(JsonStringEnumConverter<SearchDate>))] SearchDate Date,
    bool IncludeArchived,
    int Found,
    int InComments = 0,
    int InFiles = 0);

/// <summary>
/// The figures one call of the model got, with the filters they are of: a figure has no source, since a report
/// isn't a task, so the answer says where each came from. Kind is completed, cycle_time, deadlines or work_time
/// for a report, tasks_now for the count of the tasks as they are, which has no period, and duration for a task's
/// estimate (SPEC section 27.5). From and To are whole days, both included. By is the step of the series, null when
/// the figures came without one. A duration has Task, the key asked about, or Text, the task the model described,
/// and Similar, how many similar finished tasks it is of; the other kinds, and the questions saved before group
/// 34, have none of the three.
/// </summary>
public sealed record ChatFiguresDto(
    string Kind,
    string? Project,
    string? Person,
    DateOnly? From,
    DateOnly? To,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ReportGranularity>))] ReportGranularity? By,
    string? Task = null,
    string? Text = null,
    int? Similar = null);

/// <summary>
/// The tokens of the question: the searches' texts, and what the chat model read and wrote over all its rounds. Input
/// is every token the model read, those its provider read from or wrote into the prompt cache included: the cache
/// changes their price, which the call rows, the calculator (SPEC section 23.4) and the question's log show apart,
/// and not what the model read.
/// </summary>
public sealed record ChatTokensDto(int Search, int Input, int Output);
