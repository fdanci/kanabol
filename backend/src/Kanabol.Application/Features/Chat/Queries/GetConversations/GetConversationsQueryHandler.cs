using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Chat.Queries.GetConversations;

/// <summary>
/// The caller's own conversations, and nobody else's, the Admin's included (SPEC section 23.1): chat.use is checked
/// on the endpoint, and no permission reads someone else's. The latest question first, then the newest id, so two
/// conversations asked at the same moment keep their place from one page to the next.
/// </summary>
public sealed class GetConversationsQueryHandler(IAppDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetConversationsQuery, Page<ChatConversationSummaryDto>>
{
    public async Task<Result<Page<ChatConversationSummaryDto>>> Handle(GetConversationsQuery query, CancellationToken ct)
    {
        var owner = currentUser.Id;
        return await db.ChatConversations
            .Where(conversation => conversation.UserId == owner)
            .OrderByDescending(conversation => conversation.LastAskedAt)
            .ThenByDescending(conversation => conversation.Id)
            .Select(conversation => new ChatConversationSummaryDto(
                conversation.Id,
                conversation.Title,
                conversation.StartedAt,
                conversation.LastAskedAt,
                conversation.Questions.Count))
            .ToPage(query.Page, query.PageSize, ct);
    }
}
