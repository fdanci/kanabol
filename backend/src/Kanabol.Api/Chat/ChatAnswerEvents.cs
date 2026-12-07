using System.Text;
using System.Text.Json;
using Kanabol.Api.Errors;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Chat.Commands.AskChat;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Kanabol.Api.Chat;

/// <summary>
/// The answer that flows, written to the page as server-sent events (SPEC section 28.6): started, with the id the
/// answer is stopped by; text, each piece with the names; reset, when the text so far isn't the answer; and at the
/// end either answer, the same JSON as the whole answer, or error, a ProblemDetails with the code of the failure. The
/// response begins only with started, so a question refused before it gets its status as before. When the asker is
/// gone, writing stops and the answer goes on to its end (section 28.4): nothing here throws. No text is logged.
/// </summary>
public sealed class ChatAnswerEvents(HttpContext context, ILogger<ChatAnswerEvents> logger) : IChatAnswerListener
{
    public const string MediaType = "text/event-stream";

    private readonly JsonSerializerOptions _json = context.RequestServices.GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>().Value.JsonSerializerOptions;

    /// <summary>Whether the response began, with started: after it, the end is an event, not a status.</summary>
    public bool Started { get; private set; }

    /// <summary>Whether the asker was gone before the end.</summary>
    public bool Lost { get; private set; }

    /// <summary>Whether the request asked for the answer as it flows, with Accept: text/event-stream.</summary>
    public static bool AreAskedFor(HttpRequest request) =>
        request.GetTypedHeaders().Accept.Any(accepted => accepted.MediaType.Equals(MediaType, StringComparison.OrdinalIgnoreCase));

    public async Task StartedAsync(Guid answerId)
    {
        var response = context.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = $"{MediaType}; charset=utf-8";
        response.Headers.CacheControl = "no-cache";
        // nginx sends what comes at once, instead of gathering the whole answer (section 28.6).
        response.Headers["X-Accel-Buffering"] = "no";
        Started = true;
        await Send("started", new { answerId });
    }

    public Task WrittenAsync(string text) => Send("text", new { text });

    public Task WithdrawnAsync() => Send("reset", new { });

    /// <summary>The end: the whole answer, or the failure with its code, as its status would have said it.</summary>
    public Task EndAsync(Result<ChatAnswerDto> result)
    {
        if (result.IsSuccess)
        {
            return Send("answer", result.Value);
        }

        var problem = result.Error.ToProblemDetails();
        ProblemDetailsEnrichment.AddTraceIds(context, problem);
        return Send("error", problem);
    }

    private async Task Send<T>(string name, T data)
    {
        if (Lost)
        {
            return;
        }

        var written = new StringBuilder()
            .Append("event: ").Append(name).Append('\n')
            .Append("data: ").Append(JsonSerializer.Serialize(data, data!.GetType(), _json)).Append("\n\n")
            .ToString();
        try
        {
            // Not the request's token: a write after the asker left fails here and is caught, and the answer goes on.
            await context.Response.WriteAsync(written, Encoding.UTF8, CancellationToken.None);
            await context.Response.Body.FlushAsync(CancellationToken.None);
        }
        catch (Exception failure) when (failure is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            Gone();
            return;
        }

        if (context.RequestAborted.IsCancellationRequested)
        {
            Gone();
        }
    }

    private void Gone()
    {
        Lost = true;
        logger.LogInformation("The asker left while the chat's answer flowed: it goes on to its end and is saved");
    }
}
