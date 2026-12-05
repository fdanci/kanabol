using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat;

namespace Kanabol.Application.Features.Settings;

public static class ChatModelSettings
{
    /// <summary>What the card reads and what a change answers with (SPEC section 25.2).</summary>
    public static async Task<ChatModelSettingsDto> ReadChatModelSettings(this IAppDbContext db, ChatOptions options, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            return new ChatModelSettingsDto(Enabled: false, [], DefaultModel: null);
        }

        var defaultModel = await db.DefaultChatModel(options, ct);
        return new ChatModelSettingsDto(
            Enabled: true,
            [
                .. options.AvailableModels.Select(model => new ChatModelPriceDto(
                    model.Id,
                    model.Name,
                    model.InputUsdPerMillionTokens ?? 0,
                    model.OutputUsdPerMillionTokens ?? 0)),
            ],
            defaultModel.Id);
    }
}
