using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Search;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Queries.GetChatStatus;

/// <summary>
/// The chat's state (SPEC section 24.2), in the order a question meets it (section 23.5): off first, and only then the
/// limit, which isn't read with the chat off. On, it's the reading of the month the chat makes before each question,
/// one SQL and no call to a model, with the models and the default one (section 25.5), and whether the files are in
/// the search (section 26.6). No amount comes out: the money is only for chat.costs (section 23.2).
/// </summary>
public sealed class GetChatStatusQueryHandler(
    IAppDbContext db,
    IOptions<ChatOptions> options,
    IOptions<EmbeddingsOptions> embeddings,
    ChatMonthlyLimit monthlyLimit)
    : IQueryHandler<GetChatStatusQuery, ChatStatusDto>
{
    public async Task<Result<ChatStatusDto>> Handle(GetChatStatusQuery query, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return new ChatStatusDto(Enabled: false, MonthlyLimitReached: false, [], DefaultModel: null);
        }

        var month = await monthlyLimit.ReadAsync(ct);
        var defaultModel = await db.DefaultChatModel(options.Value, ct);
        return new ChatStatusDto(
            Enabled: true,
            MonthlyLimitReached: month.Reached,
            [.. options.Value.AvailableModels.Select(model => new ChatModelDto(model.Id, model.Name))],
            defaultModel.Id,
            FilesInSearch: embeddings.Value.Enabled && embeddings.Value.FilesEnabled);
    }
}
