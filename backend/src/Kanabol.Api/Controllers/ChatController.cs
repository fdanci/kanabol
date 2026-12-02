using Kanabol.Api.Authorization;
using Kanabol.Api.Errors;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kanabol.Api.Controllers;

/// <summary>
/// The chat (SPEC sections 20 and 23): one question, one answer, with no history sent to the model, for chat.use,
/// which reads over every project on its own. The answered question is saved in one of the asker's conversations.
/// The question goes in the body, not in the address: nginx's access log keeps the addresses, and the logs never
/// hold a text sent to a model (section 20.7). A POST, too, since each question records the calls it made to the
/// models and saves itself.
/// </summary>
[ApiController]
[HasPermission(Permissions.ChatUse)]
[Route("api/chat")]
public sealed class ChatController : ControllerBase
{
    /// <summary>
    /// The answer to one question, with the tasks it leans on, the searches made, the tokens used and the
    /// conversation it was saved in. Someone else's conversation is 404, as one that doesn't exist.
    /// </summary>
    [HttpPost("answers")]
    public async Task<IActionResult> Ask(
        AskChatRequest request,
        [FromServices] ICommandHandler<AskChatCommand, ChatAnswerDto> handler,
        CancellationToken ct) =>
        (await handler.Handle(new AskChatCommand(request.Question, request.IncludeArchived, request.ConversationId), ct)).ToActionResult();
}
