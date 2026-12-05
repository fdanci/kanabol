using Kanabol.Application.Abstractions.Messaging;

namespace Kanabol.Application.Features.Chat.Queries.GetChatStatus;

/// <summary>
/// Whether the chat takes questions now (SPEC section 24.2): on or off, and whether this month's calls reached the
/// monthly limit. For the chat page, which shows why its field is off before anyone asks.
/// </summary>
public sealed record GetChatStatusQuery : IQuery<ChatStatusDto>;
