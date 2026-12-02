using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Chat.Queries.GetConversations;

/// <summary>A page of the asker's own conversations, the one with the latest question first (SPEC section 23.1).</summary>
public sealed record GetConversationsQuery : IQuery<Page<ChatConversationSummaryDto>>
{
    /// <summary>A list beside the chat, not a page of its own.</summary>
    public const int DefaultPageSize = 20;

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = DefaultPageSize;
}
