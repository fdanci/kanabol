namespace Kanabol.Application.Features.Chat;

/// <summary>
/// A chat model as the pages name it (SPEC sections 25.4 and 25.5): the provider's id and the name of Chat:Models,
/// such as "Sonnet 5.5". The name is empty for a model no longer in the list. No price: the chat page shows no money.
/// </summary>
public sealed record ChatModelDto(string Id, string? Name);
