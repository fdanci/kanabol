using Kanabol.Application.Features.Chat;
using Microsoft.Extensions.Options;

namespace Kanabol.Infrastructure.Configuration;

/// <summary>
/// Checks Chat:Models at start, only with the chat on (SPEC section 25.1): at least one model, each with an id and a
/// name, neither of them twice, an effort the provider takes and its four prices above 0. A slot of compose left empty
/// in .env, every value empty, isn't a model and isn't checked; one filled by half stops the start. Each message names
/// the setting with its place in the list, Chat:Models:0:Name for the first, which is CHAT_MODEL_1_NAME in .env, and
/// never its value.
/// </summary>
public sealed class ChatModelsValidation : IValidateOptions<ChatOptions>
{
    private const string WhenOn = "when Chat:Enabled is true";

    public ValidateOptionsResult Validate(string? name, ChatOptions options)
    {
        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        List<string> failures = [];
        if (options.AvailableModels.Count == 0)
        {
            failures.Add(
                $"Chat:Models needs at least one model {WhenOn}: each with its Id, Name, Effort and four prices, "
                + "CHAT_MODEL_1_* in .env for the first.");
        }

        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        for (var place = 0; place < options.Models.Count; place++)
        {
            var model = options.Models[place];
            if (!model.IsEmpty)
            {
                failures.AddRange(FailuresOf(model, $"Chat:Models:{place}", ids, names));
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static IEnumerable<string> FailuresOf(ChatModelOptions model, string setting, HashSet<string> ids, HashSet<string> names)
    {
        if (string.IsNullOrWhiteSpace(model.Id))
        {
            yield return $"{setting}:Id is needed {WhenOn}: the id of the chat model, such as claude-sonnet-5-5.";
        }
        else if (!ids.Add(model.Id.Trim()))
        {
            yield return $"{setting}:Id is the id of a model before it in Chat:Models: each model comes once.";
        }

        if (string.IsNullOrWhiteSpace(model.Name))
        {
            yield return $"{setting}:Name is needed {WhenOn}: the name the pages show, such as Sonnet 5.5.";
        }
        else if (!names.Add(model.Name.Trim()))
        {
            yield return $"{setting}:Name is the name of a model before it in Chat:Models: the pages tell the models apart by it.";
        }

        if (!ChatModelOptions.Efforts.Contains(model.Effort, StringComparer.Ordinal))
        {
            yield return $"{setting}:Effort must be one of {string.Join(", ", ChatModelOptions.Efforts)} {WhenOn}.";
        }

        if (model.InputUsdPerMillionTokens is not > 0)
        {
            yield return $"{setting}:InputUsdPerMillionTokens is needed {WhenOn}, above 0: what a million tokens the model reads outside its prompt cache cost, in dollars, from the provider's price page.";
        }

        if (model.OutputUsdPerMillionTokens is not > 0)
        {
            yield return $"{setting}:OutputUsdPerMillionTokens is needed {WhenOn}, above 0: what a million tokens the model writes cost, in dollars, from the provider's price page.";
        }

        if (model.CacheWriteUsdPerMillionTokens is not > 0)
        {
            yield return $"{setting}:CacheWriteUsdPerMillionTokens is needed {WhenOn}, above 0: what a million tokens written into the model's prompt cache for five minutes cost, in dollars, from the provider's price page.";
        }

        if (model.CacheReadUsdPerMillionTokens is not > 0)
        {
            yield return $"{setting}:CacheReadUsdPerMillionTokens is needed {WhenOn}, above 0: what a million tokens read from the model's prompt cache cost, in dollars, from the provider's price page.";
        }
    }
}
