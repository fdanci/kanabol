using System.Text.Json.Serialization;
using Kanabol.Domain.Search;

namespace Kanabol.Application.Features.Search;

/// <summary>
/// Where a task was found, when not by its own title and description (SPEC section 26.6): Comment, with its author
/// and when it was written, or File, with the file's name. No text: the search and the sources say where, and the
/// task's panel shows the rest. The same in a search's results and in a chat answer's sources.
/// </summary>
public sealed record FoundInDto(
    [property: JsonConverter(typeof(JsonStringEnumConverter<EmbeddingSource>))] EmbeddingSource Kind,
    string? Author,
    DateTimeOffset? At,
    string? FileName)
{
    /// <summary>Null for a task found by its own text, which needs nothing said.</summary>
    public static FoundInDto? From(FoundIn? foundIn) =>
        foundIn is null ? null : new FoundInDto(foundIn.Kind, foundIn.Author, foundIn.At, foundIn.FileName);
}
