using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Queries.GetConversation;

/// <summary>
/// The caller's own conversation (SPEC section 23.1). Someone else's, the Admin's asking included, reads as one that
/// doesn't exist, so it can't tell that one does. Each question comes back as its asker got it, the lists read from
/// the JSON they were saved as. The models are named from Chat:Models, with the chat off too (section 25.4).
/// </summary>
public sealed class GetConversationQueryHandler(IAppDbContext db, ICurrentUser currentUser, IOptions<ChatOptions> options)
    : IQueryHandler<GetConversationQuery, ChatConversationDto>
{
    public async Task<Result<ChatConversationDto>> Handle(GetConversationQuery query, CancellationToken ct)
    {
        var owner = currentUser.Id;
        var conversation = await db.ChatConversations
            .AsNoTracking()
            .Include(found => found.Questions)
            .SingleOrDefaultAsync(found => found.Id == query.ConversationId && found.UserId == owner, ct);
        if (conversation is null)
        {
            return ChatErrors.ConversationNotFound;
        }

        return new ChatConversationDto(
            conversation.Id,
            conversation.Title,
            conversation.StartedAt,
            conversation.LastAskedAt,
            [.. conversation.Questions.OrderBy(question => question.AskedAt).ThenBy(question => question.Id).Select(question => ChatQuestionDto.From(question, options.Value))],
            options.Value.Describe(conversation.Model));
    }
}
