using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Queries.GetChatStatus;

/// <summary>
/// The chat's state (SPEC section 24.2), in the order a question meets it (section 23.5): off first, and only then the
/// limit, which isn't read with the chat off. On, it's the reading of the month the chat makes before each question,
/// one SQL and no call to a model. No amount comes out: the money is only for chat.costs (section 23.2).
/// </summary>
public sealed class GetChatStatusQueryHandler(IOptions<ChatOptions> options, ChatMonthlyLimit monthlyLimit)
    : IQueryHandler<GetChatStatusQuery, ChatStatusDto>
{
    public async Task<Result<ChatStatusDto>> Handle(GetChatStatusQuery query, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return new ChatStatusDto(Enabled: false, MonthlyLimitReached: false);
        }

        var month = await monthlyLimit.ReadAsync(ct);
        return new ChatStatusDto(Enabled: true, MonthlyLimitReached: month.Reached);
    }
}
