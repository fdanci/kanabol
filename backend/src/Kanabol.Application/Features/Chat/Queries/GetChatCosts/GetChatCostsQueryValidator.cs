using FluentValidation;

namespace Kanabol.Application.Features.Chat.Queries.GetChatCosts;

public sealed class GetChatCostsQueryValidator : AbstractValidator<GetChatCostsQuery>
{
    public GetChatCostsQueryValidator()
    {
        RuleFor(query => query.By).IsInEnum();
        RuleFor(query => query.To)
            .Cascade(CascadeMode.Stop)
            .Must((query, to) => (query.From is null) == (to is null))
            .WithMessage("Give both from and to, or neither.")
            .Must((query, to) => query.From is not { } from || to is not { } last || last >= from)
            .WithMessage("The period ends on the day it starts or after it.")
            .Must((query, to) => query.From is not { } from || to is not { } last || last.DayNumber - from.DayNumber < GetChatCostsQuery.MaxDays)
            .WithMessage($"The period is at most {GetChatCostsQuery.MaxDays} days.");
    }
}
