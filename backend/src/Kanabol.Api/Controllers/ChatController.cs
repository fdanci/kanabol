using Kanabol.Api.Authorization;
using Kanabol.Api.Chat;
using Kanabol.Api.Errors;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Kanabol.Application.Features.Chat.Commands.DeleteConversation;
using Kanabol.Application.Features.Chat.Commands.StopChatAnswer;
using Kanabol.Application.Features.Chat.Queries.GetChatStatus;
using Kanabol.Application.Features.Chat.Queries.GetConversation;
using Kanabol.Application.Features.Chat.Queries.GetConversations;
using Kanabol.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kanabol.Api.Controllers;

/// <summary>
/// The chat (SPEC sections 20, 23 and 24): one question, one answer, with no history sent to the model, for chat.use,
/// which reads over every project on its own. The answered question is saved in one of the asker's conversations,
/// which only the asker lists, reads and deletes. The status tells the chat page whether a question can be asked. The question goes in the body, not in the address: nginx's access
/// log keeps the addresses, and the logs never hold a text sent to a model (section 20.7). A POST, too, since each
/// question records the calls it made to the models and saves itself. From group 35 the answer can flow, and be
/// stopped by its asker (section 28).
/// </summary>
[ApiController]
[HasPermission(Permissions.ChatUse)]
[Route("api/chat")]
public sealed class ChatController : ControllerBase
{
    /// <summary>
    /// The answer to one question, with the tasks it leans on, the searches made, the tokens used, the conversation it
    /// was saved in and the model it was asked on. Someone else's conversation is 404, as one that doesn't exist. A
    /// model chosen without chat.choose_model is 403, read from the token in the handler (SPEC section 25.4).
    /// </summary>
    /// <remarks>
    /// With Accept: text/event-stream the answer flows (SPEC section 28.6), as ChatAnswerEvents writes it, once the
    /// checks that refuse a question have passed; a refusal before that is its status, as without it. The answer then
    /// runs on its own, not on the request: the asker leaving doesn't stop it, only the stop or the API's own end does
    /// (section 28.4).
    /// </remarks>
    [HttpPost("answers")]
    public async Task<IActionResult> Ask(
        AskChatRequest request,
        [FromServices] ICommandHandler<AskChatCommand, ChatAnswerDto> handler,
        [FromServices] IHostApplicationLifetime lifetime,
        [FromServices] ILogger<ChatAnswerEvents> logger,
        CancellationToken ct)
    {
        var command = new AskChatCommand(request.Question, request.IncludeArchived, request.ConversationId, request.Model);
        if (!ChatAnswerEvents.AreAskedFor(Request))
        {
            return (await handler.Handle(command, ct)).ToActionResult();
        }

        var events = new ChatAnswerEvents(HttpContext, logger);
        var result = await handler.Handle(command with { Listener = events }, lifetime.ApplicationStopping);
        if (!events.Started)
        {
            return result.ToActionResult();
        }

        await events.EndAsync(result);
        return new EmptyResult();
    }

    /// <summary>
    /// Stops one of the caller's answers while it flows, by the id its first event gave (SPEC section 28.3): it's
    /// saved with what came. 204, or 404 Chat.AnswerNotFound for one that ended, doesn't exist or is someone else's.
    /// </summary>
    [HttpPost("answers/{id:guid}/stop")]
    public async Task<IActionResult> StopAnswer(
        Guid id,
        [FromServices] ICommandHandler<StopChatAnswerCommand, Unit> handler,
        CancellationToken ct) =>
        (await handler.Handle(new StopChatAnswerCommand(id), ct)).ToActionResult();

    /// <summary>
    /// Whether the chat takes questions now: on or off, and whether this month's calls reached the monthly limit, with
    /// no amount (SPEC section 24.2), and the chat's models with the default one (section 25.5). It asks no model, so
    /// it answers with the chat off.
    /// </summary>
    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(
        [FromServices] IQueryHandler<GetChatStatusQuery, ChatStatusDto> handler,
        CancellationToken ct) =>
        (await handler.Handle(new GetChatStatusQuery(), ct)).ToActionResult();

    /// <summary>A page of the caller's own conversations, the one with the latest question first, 20 by default.</summary>
    [HttpGet("conversations")]
    public async Task<IActionResult> GetConversations(
        [FromServices] IQueryHandler<GetConversationsQuery, Page<ChatConversationSummaryDto>> handler,
        CancellationToken ct,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = GetConversationsQuery.DefaultPageSize) =>
        (await handler.Handle(new GetConversationsQuery { Page = page, PageSize = pageSize }, ct)).ToActionResult();

    /// <summary>One of the caller's conversations, with its questions in order; someone else's is 404.</summary>
    [HttpGet("conversations/{id:guid}")]
    public async Task<IActionResult> GetConversation(
        Guid id,
        [FromServices] IQueryHandler<GetConversationQuery, ChatConversationDto> handler,
        CancellationToken ct) =>
        (await handler.Handle(new GetConversationQuery(id), ct)).ToActionResult();

    /// <summary>Deletes one of the caller's conversations for good, with its questions; the costs stay. Someone else's is 404.</summary>
    [HttpDelete("conversations/{id:guid}")]
    public async Task<IActionResult> DeleteConversation(
        Guid id,
        [FromServices] ICommandHandler<DeleteConversationCommand, Unit> handler,
        CancellationToken ct) =>
        (await handler.Handle(new DeleteConversationCommand(id), ct)).ToActionResult();
}
