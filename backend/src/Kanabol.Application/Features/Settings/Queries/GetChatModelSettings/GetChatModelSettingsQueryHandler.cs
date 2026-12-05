using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Settings.Queries.GetChatModelSettings;

/// <summary>settings.manage, checked on the endpoint, from the token, as for every read.</summary>
public sealed class GetChatModelSettingsQueryHandler(IAppDbContext db, IOptions<ChatOptions> options)
    : IQueryHandler<GetChatModelSettingsQuery, ChatModelSettingsDto>
{
    public async Task<Result<ChatModelSettingsDto>> Handle(GetChatModelSettingsQuery query, CancellationToken ct) =>
        await db.ReadChatModelSettings(options.Value, ct);
}
