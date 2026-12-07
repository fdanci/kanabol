using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Chat.Commands.StopChatAnswer;

/// <summary>Stops one of the asker's answers while it flows, by the id it began with (SPEC section 28.3).</summary>
public sealed record StopChatAnswerCommand(Guid AnswerId) : ICommand<Unit>;
