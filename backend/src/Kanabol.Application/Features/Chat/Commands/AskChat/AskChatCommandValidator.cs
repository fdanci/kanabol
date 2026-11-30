using FluentValidation;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Chat.Commands.AskChat;

public sealed class AskChatCommandValidator : AbstractValidator<AskChatCommand>
{
    public AskChatCommandValidator() =>
        RuleFor(command => command.Question)
            .NotEmpty()
            .MaximumLength(AskChatCommand.MaxQuestionLength)
            .HasNoHiddenCharacters();
}
