using Kanabol.Application.Abstractions.Messaging;

namespace Kanabol.Application.Features.Settings.Queries.GetChatModelSettings;

/// <summary>The chat's models with their list prices and the default one, for settings.manage (SPEC section 25.2).</summary>
public sealed record GetChatModelSettingsQuery : IQuery<ChatModelSettingsDto>;
