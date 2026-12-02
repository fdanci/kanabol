using Kanabol.Api.Authorization;
using Kanabol.Api.Errors;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Queries.GetChatCosts;
using Kanabol.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kanabol.Api.Controllers;

/// <summary>
/// The cost calculator (SPEC section 23.4), for chat.costs and not chat.use: a controller of its own, since the
/// chat's asks chat.use on every action. Models' calls, tokens and dollars only, never a text or a person.
/// </summary>
[ApiController]
[HasPermission(Permissions.ChatCosts)]
[Route("api/chat/costs")]
public sealed class ChatCostsController : ControllerBase
{
    /// <summary>
    /// What the calls to the chat model and to the embedding model cost, by month or by day, from from to to, both
    /// included, on the work schedule's clock. Without from and to: by month, the last 12 months; by day, this month.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetCosts(
        [FromServices] IQueryHandler<GetChatCostsQuery, ChatCostsDto> handler,
        CancellationToken ct,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] ChatCostStep by = ChatCostStep.Month) =>
        (await handler.Handle(new GetChatCostsQuery(from, to, by), ct)).ToActionResult();
}
