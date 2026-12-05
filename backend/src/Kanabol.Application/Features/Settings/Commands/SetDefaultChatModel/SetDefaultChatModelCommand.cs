using Kanabol.Application.Abstractions.Messaging;

namespace Kanabol.Application.Features.Settings.Commands.SetDefaultChatModel;

/// <summary>The id of a model of Chat:Models, the default for new conversations from now on (SPEC section 25.2).</summary>
public sealed record SetDefaultChatModelCommand(string DefaultModel) : ICommand<ChatModelSettingsDto>;
