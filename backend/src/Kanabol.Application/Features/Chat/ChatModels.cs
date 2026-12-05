using Kanabol.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Kanabol.Application.Features.Chat;

/// <summary>The chat's models as the pages name them, and the default one (SPEC sections 25.2 and 25.4).</summary>
public static class ChatModels
{
    /// <summary>
    /// The model a new conversation gets when nobody chose one (SPEC section 25.2): the Admin's choice, from the one
    /// row of chat_settings, while it's in Chat:Models; otherwise, or without the row, as in tests that empty every
    /// table, the first of the list. Read only with the chat on, when the list was checked at start.
    /// </summary>
    public static async Task<ChatModelOptions> DefaultChatModel(this IAppDbContext db, ChatOptions options, CancellationToken ct)
    {
        var chosen = await db.ChatSettings.AsNoTracking().Select(settings => settings.DefaultModel).FirstOrDefaultAsync(ct);
        return options.Find(chosen) ?? options.FirstModel();
    }

    /// <summary>
    /// The model with its name from Chat:Models, read with the chat off too; an id no longer in the list has no name,
    /// and the page shows the id (SPEC section 25.4). Null for a question or conversation from before group 33.
    /// </summary>
    public static ChatModelDto? Describe(this ChatOptions options, string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        var name = options.Find(id)?.Name;
        return new ChatModelDto(id, string.IsNullOrWhiteSpace(name) ? null : name);
    }
}
