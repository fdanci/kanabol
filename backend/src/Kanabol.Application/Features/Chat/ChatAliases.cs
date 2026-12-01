using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kanabol.Application.Features.Chat;

/// <summary>
/// The aliases of one request to the chat (SPEC section 22): people's names don't go to the chat model. Hide puts
/// an alias, as Om-3, in place of every whole display name in a text that leaves for the model; Show puts the names
/// back in what the model wrote. An alias stands for a name, not for an account, and is given in the order the
/// names come up in this request, so the numbers start again with every request and two requests can't be tied
/// together by them. A name is found in any case and with or without diacritics, and only whole: a first name
/// alone, a nickname or a declined name passes as written.
/// </summary>
public sealed partial class ChatAliases
{
    private const string Prefix = "Om";

    /// <summary>A hyphen that looks the same and is never written in an alias: what a person wrote as Om-3 leaves with it, so it isn't taken for somebody's alias on the way back.</summary>
    private const char OtherHyphen = '\u2011';

    private const int ShortestName = 2;
    private const int PatienceMs = 1000;

    private static readonly JsonWriterOptions _written = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);
    private readonly List<string> _given = [];
    private readonly Regex? _named;

    /// <summary>The display names of all users. Two that differ only by case or diacritics are one name here, the first one's.</summary>
    public ChatAliases(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            var plain = string.Join(' ', Words(name));
            if (plain.Length >= ShortestName)
            {
                _names.TryAdd(plain, string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
            }
        }

        if (_names.Count > 0)
        {
            // The longer name first, so "Ana Popescu" isn't taken for "Ana Pop"; a name ends where its last word does.
            var any = string.Join('|', _names.Keys
                .OrderByDescending(name => name.Length)
                .ThenBy(name => name, StringComparer.Ordinal)
                .Select(name => string.Join(@"\s+", name.Split(' ').Select(Regex.Escape))));
            _named = new Regex(
                $@"(?<![\p{{L}}\p{{N}}])(?<!\p{{L}}[-\u2011])(?:{any})(?![\p{{L}}\p{{N}}])(?![-\u2011]\p{{L}})",
                RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
                TimeSpan.FromMilliseconds(PatienceMs));
        }
    }

    /// <summary>How many names got an alias in this request.</summary>
    public int Count => _given.Count;

    /// <summary>The text as it leaves for the model: an alias in place of every whole name.</summary>
    public string Hide(string text)
    {
        var apart = AliasAsWritten().Replace(text, match => $"{match.Groups["prefix"].Value}{OtherHyphen}{match.Groups["number"].Value}");
        if (_named is null)
        {
            return apart;
        }

        var (plain, at) = Plain(apart);
        var hidden = new StringBuilder(apart.Length);
        var from = 0;
        foreach (Match match in _named.Matches(plain))
        {
            var start = at[match.Index];
            var end = match.Index + match.Length < plain.Length ? at[match.Index + match.Length] : apart.Length;
            hidden.Append(apart, from, start - from).Append(AliasOf(string.Join(' ', match.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
            from = end;
        }

        return hidden.Append(apart, from, apart.Length - from).ToString();
    }

    /// <summary>The text as a person or a tool gets it: the name in place of every alias given in this request. An alias that wasn't given stays as written.</summary>
    public string Show(string text)
    {
        var named = AliasAsWritten().Replace(text, match =>
        {
            var number = match.Groups["number"].Value;
            return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var given)
                && given >= 1
                && given <= _given.Count
                && number == given.ToString(CultureInfo.InvariantCulture)
                    ? _given[given - 1]
                    : match.Value;
        });
        return AliasSetApart().Replace(named, "${prefix}-${number}");
    }

    /// <summary>A tool's result as it leaves for the model: every text in it and every name of a field goes through Hide. What isn't JSON is taken as a text.</summary>
    public string HideJson(string json) => Json(json, Hide);

    /// <summary>The arguments of a tool call as the tool gets them: every text in them goes through Show. What isn't JSON is taken as a text.</summary>
    public string ShowJson(string json) => Json(json, Show);

    [GeneratedRegex(@"(?<![\p{L}\p{N}\-\u2011])(?<prefix>" + Prefix + @")-(?<number>\d+)(?!\p{N})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, PatienceMs)]
    private static partial Regex AliasAsWritten();

    [GeneratedRegex(@"(?<![\p{L}\p{N}\-\u2011])(?<prefix>" + Prefix + @")\u2011(?<number>\d+)(?!\p{N})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, PatienceMs)]
    private static partial Regex AliasSetApart();

    private string AliasOf(string plainName)
    {
        if (!_aliases.TryGetValue(plainName, out var alias))
        {
            _given.Add(_names[plainName]);
            alias = string.Create(CultureInfo.InvariantCulture, $"{Prefix}-{_given.Count}");
            _aliases[plainName] = alias;
        }

        return alias;
    }

    private static string Json(string json, Func<string, string> change)
    {
        try
        {
            using var read = JsonDocument.Parse(json);
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, _written))
            {
                Write(read.RootElement, writer, change);
            }

            return Encoding.UTF8.GetString(buffer.ToArray());
        }
        catch (JsonException)
        {
            return change(json);
        }
    }

    private static void Write(JsonElement element, Utf8JsonWriter writer, Func<string, string> change)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var field in element.EnumerateObject())
                {
                    writer.WritePropertyName(change(field.Name));
                    Write(field.Value, writer, change);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    Write(item, writer, change);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(change(element.GetString()!));
                break;
            default:
                // A number, true, false or null, as it was written.
                writer.WriteRawValue(element.GetRawText());
                break;
        }
    }

    /// <summary>The words of a name in lower case and without diacritics, so "stefan" finds "Ștefan".</summary>
    private static string[] Words(string name) => Plain(name).Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// The text in lower case and without diacritics, and for each of its letters where it stands in the text as
    /// written, so what is found in the plain text can be replaced in the written one.
    /// </summary>
    private static (string Text, int[] At) Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        var at = new List<int>(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var letter = text[index];
            if (letter < 128 || char.IsSurrogate(letter))
            {
                // Half of a pair, as in an emoji, can't be taken apart alone.
                plain.Append(char.ToLowerInvariant(letter));
                at.Add(index);
                continue;
            }

            foreach (var part in letter.ToString().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(part) != UnicodeCategory.NonSpacingMark)
                {
                    plain.Append(char.ToLowerInvariant(part));
                    at.Add(index);
                }
            }
        }

        return (plain.ToString(), [.. at]);
    }
}
