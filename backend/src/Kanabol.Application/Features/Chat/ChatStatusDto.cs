namespace Kanabol.Application.Features.Chat;

/// <summary>
/// Whether the chat takes questions (SPEC section 24.2). Enabled is Chat:Enabled. MonthlyLimitReached says this month's
/// calls reached Chat:MonthlyLimitUsd, so the chat refuses questions until the next month; false with the chat off,
/// whose limit isn't read. No amount and no limit: those are only for chat.costs (section 23.2). Models are those of
/// Chat:Models, in their order, by id and name, and DefaultModel the id of the one a new conversation gets when
/// nobody chooses (section 25.5): a model's name isn't money. FilesInSearch is Embeddings:FilesEnabled, so a new
/// conversation can say whether the files are searched too (section 26.6). With the chat off, no model, no default and
/// no files.
/// </summary>
public sealed record ChatStatusDto(
    bool Enabled,
    bool MonthlyLimitReached,
    IReadOnlyList<ChatModelDto> Models,
    string? DefaultModel,
    bool FilesInSearch = false);
