namespace Kanabol.Api.Controllers;

/// <summary>The id of a model of Chat:Models, the default for new conversations (SPEC section 25.2).</summary>
public sealed record SetDefaultChatModelRequest(string? DefaultModel);
