using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Chat.Commands.DeleteConversation;

/// <summary>One of the asker's conversations, deleted for good with its questions (SPEC section 23.1).</summary>
public sealed record DeleteConversationCommand(Guid ConversationId) : ICommand<Unit>;
