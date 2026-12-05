using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kanabol.Application.Features.Chat.Commands.DeleteConversation;

/// <summary>
/// Deletes one of the caller's conversations for good, with its questions (SPEC section 23.1): an exception to
/// archiving, since the texts are the asker's. The database takes the questions with it. The calls to the models
/// stay, for the costs: they hold no text and no link to it. Someone else's conversation reads as one that doesn't
/// exist, and is left alone; so is a second delete of the same one. The log has the id, never the title.
/// </summary>
public sealed class DeleteConversationCommandHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    ILogger<DeleteConversationCommandHandler> logger) : ICommandHandler<DeleteConversationCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteConversationCommand command, CancellationToken ct)
    {
        var owner = currentUser.Id;
        var deleted = await db.ChatConversations
            .Where(conversation => conversation.Id == command.ConversationId && conversation.UserId == owner)
            .ExecuteDeleteAsync(ct);
        if (deleted == 0)
        {
            return ChatErrors.ConversationNotFound;
        }

        logger.LogInformation("Chat conversation {ConversationId} deleted with its questions", command.ConversationId);
        return Unit.Value;
    }
}
