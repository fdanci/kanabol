namespace Kanabol.Application.Features.Chat;

/// <summary>
/// Whether the chat takes questions (SPEC section 24.2). Enabled is Chat:Enabled. MonthlyLimitReached says this month's
/// calls reached Chat:MonthlyLimitUsd, so the chat refuses questions until the next month; false with the chat off,
/// whose limit isn't read. No amount and no limit: those are only for chat.costs (section 23.2).
/// </summary>
public sealed record ChatStatusDto(bool Enabled, bool MonthlyLimitReached);
