using FluentValidation;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Chat.Commands.AskChat;

/// <summary>
/// The question, and a model only for a new conversation: a started one keeps its model (SPEC section 25.4). Whether
/// the model is in the list is the handler's to say, after the chat off and chat.choose_model.
/// </summary>
public sealed class AskChatCommandValidator : AbstractValidator<AskChatCommand>
{
    public AskChatCommandValidator()
    {
        RuleFor(command => command.Question)
            .NotEmpty()
            .MaximumLength(AskChatCommand.MaxQuestionLength)
            .HasNoHiddenCharacters();
        RuleFor(command => command.Model)
            .Null()
            .When(command => command.ConversationId is not null)
            .WithMessage("A started conversation keeps its model: a model goes only with a new conversation.");
    }
}
