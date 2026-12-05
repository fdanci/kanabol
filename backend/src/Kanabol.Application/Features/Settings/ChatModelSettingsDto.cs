namespace Kanabol.Application.Features.Settings;

/// <summary>
/// The card "Model de chat" (SPEC section 25.2): whether the chat is on, the models of Chat:Models in their order,
/// each with its list prices, and the id of the default one now. With the chat off, whose configuration isn't
/// checked, the list is empty and there is no default.
/// </summary>
public sealed record ChatModelSettingsDto(bool Enabled, IReadOnlyList<ChatModelPriceDto> Models, string? DefaultModel);

/// <summary>
/// A model with what a million tokens it reads and writes cost, in dollars: what the model costs, not what the chat
/// spent, which stays for chat.costs (SPEC section 25.2).
/// </summary>
public sealed record ChatModelPriceDto(string Id, string Name, decimal InputUsdPerMillionTokens, decimal OutputUsdPerMillionTokens);
