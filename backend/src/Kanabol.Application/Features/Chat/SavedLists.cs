using System.Text.Json;

namespace Kanabol.Application.Features.Chat;

/// <summary>
/// The sources, searches and figures of a saved question, as JSON lists (SPEC section 23.1), written and read with
/// the web defaults the API answers with, so a saved question holds what its asker got, in the same shape, and
/// gives it back the same.
/// </summary>
public static class SavedLists
{
    private static readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web);

    public static string Write<T>(IReadOnlyList<T> items) => JsonSerializer.Serialize(items, _options);

    /// <summary>A list the domain checked when it was saved; an empty one for JSON null, which it never holds.</summary>
    public static IReadOnlyList<T> Read<T>(string json) => JsonSerializer.Deserialize<List<T>>(json, _options) ?? [];
}
