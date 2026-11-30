using Kanabol.Api.Authorization;
using Kanabol.Api.Errors;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kanabol.Api.Controllers;

/// <summary>
/// The chat's first answer (SPEC section 20): one question, one answer, with no history, for chat.use, which reads
/// over every project on its own. The question goes in the body, not in the address: nginx's access log keeps the
/// addresses, and the logs never hold a text sent to a model (section 20.7). A POST, too, since each question
/// records the calls it made to the models.
/// </summary>
[ApiController]
[HasPermission(Permissions.ChatUse)]
[Route("api/chat")]
public sealed class ChatController : ControllerBase
{
    /// <summary>The answer to one question, with the tasks it leans on, the searches made and the tokens used.</summary>
    [HttpPost("answers")]
    public async Task<IActionResult> Ask(
        AskChatRequest request,
        [FromServices] ICommandHandler<AskChatCommand, ChatAnswerDto> handler,
        CancellationToken ct) =>
        (await handler.Handle(new AskChatCommand(request.Question, request.IncludeArchived), ct)).ToActionResult();
}
