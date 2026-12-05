using FluentValidation;

namespace Kanabol.Application.Features.Settings.Commands.SetDefaultChatModel;

/// <summary>
/// Only that a model is named: whether it's in the list is the handler's to say, after the chat off, since the list
/// is checked only with the chat on (SPEC section 25.2).
/// </summary>
public sealed class SetDefaultChatModelCommandValidator : AbstractValidator<SetDefaultChatModelCommand>
{
    public SetDefaultChatModelCommandValidator() =>
        RuleFor(command => command.DefaultModel).NotEmpty().WithMessage("Choose a chat model.");
}
