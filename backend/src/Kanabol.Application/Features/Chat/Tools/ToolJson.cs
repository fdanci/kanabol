using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// What every tool of the chat reads from the model and writes for it (SPEC sections 20.3 and 21.2), in one place,
/// so two tools never read the same argument in two ways. The model writes the arguments as JSON; a tool reads
/// from them only the names it knows and writes its result back as JSON, in snake case.
/// </summary>
public static class ToolJson
{
    // Romanian stays readable instead of \uXXXX, which would cost several tokens for every letter with a diacritic.
    private static readonly JsonSerializerOptions _options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static readonly JsonSerializerOptions _withoutNulls = new(_options)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Write(object value) => JsonSerializer.Serialize(value, _options);

    /// <summary>One object, without what isn't there: a null costs tokens at every later round and says nothing a missing name doesn't.</summary>
    public static string WriteShort(object value) => JsonSerializer.Serialize(value, _withoutNulls);

    /// <summary>
    /// Two objects written as one, the first one's names first: what every result of a tool starts with, then its
    /// own. What isn't there isn't written: a null costs tokens at every later round and says nothing a missing
    /// name doesn't.
    /// </summary>
    public static string Write(object first, object second)
    {
        var whole = JsonSerializer.SerializeToNode(first, _withoutNulls)!.AsObject();
        foreach (var (name, value) in JsonSerializer.SerializeToNode(second, _withoutNulls)!.AsObject())
        {
            whole[name] = value?.DeepClone();
        }

        return whole.ToJsonString(_withoutNulls);
    }

    /// <summary>False when the arguments aren't JSON. What is read may still be something other than an object.</summary>
    public static bool TryRead(string json, out JsonElement root)
    {
        try
        {
            root = JsonSerializer.Deserialize<JsonElement>(json);
            return true;
        }
        catch (JsonException)
        {
            root = default;
            return false;
        }
    }

    /// <summary>A text argument, trimmed. Null when it's missing, empty, or isn't a text.</summary>
    public static string? Text(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;
}
