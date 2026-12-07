using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Microsoft.Extensions.Logging;

namespace Kanabol.Application.Features.Chat.Commands.StopChatAnswer;

/// <summary>
/// Stops one of the caller's answers while it flows (SPEC section 28.3): the answer closes its call to the model, or
/// doesn't make the next one, and is saved with what came. One that ended, one that doesn't exist and someone else's
/// all read as Chat.AnswerNotFound, and nothing is stopped. The log has the id, never a text.
/// </summary>
public sealed class StopChatAnswerCommandHandler(
    ChatAnswers answers,
    ICurrentUser currentUser,
    ILogger<StopChatAnswerCommandHandler> logger) : ICommandHandler<StopChatAnswerCommand, Unit>
{
    public Task<Result<Unit>> Handle(StopChatAnswerCommand command, CancellationToken ct)
    {
        if (!answers.Stop(currentUser.Id, command.AnswerId))
        {
            return Task.FromResult<Result<Unit>>(ChatErrors.AnswerNotFound);
        }

        logger.LogInformation("The chat's answer {AnswerId} was stopped by its asker", command.AnswerId);
        return Task.FromResult<Result<Unit>>(Unit.Value);
    }
}
