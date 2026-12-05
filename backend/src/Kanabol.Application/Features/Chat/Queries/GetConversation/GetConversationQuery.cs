using Kanabol.Application.Abstractions.Messaging;

namespace Kanabol.Application.Features.Chat.Queries.GetConversation;

/// <summary>One of the asker's conversations, with its questions in the order they were asked (SPEC section 23.1).</summary>
public sealed record GetConversationQuery(Guid ConversationId) : IQuery<ChatConversationDto>;
