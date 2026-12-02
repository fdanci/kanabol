using System.Text.Json;

namespace Kanabol.Application.Features.Chat;

/// <summary>
/// The sources, searches and figures of a saved question, as JSON lists (SPEC section 23.1), written with the web
/// defaults the API answers with, so a saved question holds what its asker got, in the same shape.
/// </summary>
public static class SavedLists
{
    private static readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web);

    public static string Write<T>(IReadOnlyList<T> items) => JsonSerializer.Serialize(items, _options);
}
