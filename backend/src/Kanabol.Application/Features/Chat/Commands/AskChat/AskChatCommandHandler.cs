using System.Diagnostics;
using System.Text.RegularExpressions;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Settings;
using Kanabol.Domain.Chat;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Commands.AskChat;

/// <summary>
/// The tool loop (SPEC section 20.2), for chat.use, checked on the endpoint. The model is asked with the
/// instructions, the question and the tools; while it asks for tools, the application runs every one it asked for
/// and sends all the results back in one message, until it writes an answer or has asked Chat:MaxToolRounds times.
/// The model never touches the database: it asks, and this code runs. Each call the model answered is recorded with
/// its tokens, at once, so a later failure doesn't lose it. The sources are set here, from what the searches gave
/// back, not by the model. The logs hold numbers, never a text.
/// </summary>
public sealed class AskChatCommandHandler(
    IChatModel model,
    SearchTasksTool search,
    IAppDbContext db,
    IOptions<ChatOptions> options,
    IOptions<ScheduleOptions> schedule,
    IClock clock,
    ILogger<AskChatCommandHandler> logger) : ICommandHandler<AskChatCommand, ChatAnswerDto>
{
    public async Task<Result<ChatAnswerDto>> Handle(AskChatCommand command, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return ChatErrors.TurnedOff;
        }

        var started = Stopwatch.GetTimestamp();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, schedule.Value.Zone()).DateTime);
        var instructions = ChatInstructions.For(today);
        List<ChatMessage> messages = [new ChatMessage.FromPerson(command.Question)];
        List<SearchToolRun> runs = [];
        var (rounds, input, output) = (0, 0, 0);

        while (true)
        {
            ChatReply reply;
            try
            {
                reply = await model.AskAsync(new ChatRequest(instructions, messages, [SearchTasksTool.Definition]), ct);
            }
            catch (ChatFailedException failure)
            {
                // The message has the status, never the conversation; the exception inside it may quote the request, so it stays out.
                logger.LogWarning("The chat model failed after {RoundCount} tool rounds: {Reason}", rounds, failure.Message);
                return ChatErrors.ModelFailed;
            }

            db.ChatCalls.Add(new ChatCall(reply.Model, reply.InputTokens, reply.OutputTokens, clock.UtcNow));
            await db.SaveChangesAsync(ct);
            input += reply.InputTokens;
            output += reply.OutputTokens;

            var outcome = reply.End switch
            {
                ChatEnd.Answered => ChatOutcome.Answered,
                ChatEnd.CutShort => ChatOutcome.CutShort,
                ChatEnd.Refused => ChatOutcome.Refused,
                _ when rounds == options.Value.MaxToolRounds => ChatOutcome.RoundLimit,
                _ => (ChatOutcome?)null,
            };
            if (outcome is { } ended)
            {
                var text = ended is ChatOutcome.Answered or ChatOutcome.CutShort ? reply.Text : "";
                var sources = Sources(text, runs);
                logger.LogInformation(
                    "The chat ended as {Outcome} after {RoundCount} tool rounds and {SearchCount} searches, with {InputTokens} tokens read and {OutputTokens} written, {SearchTokens} for the searches, {SourceCount} sources, in {ElapsedMs:0} ms",
                    ended,
                    rounds,
                    runs.Count(run => run.Filters is not null),
                    input,
                    output,
                    runs.Sum(run => run.Tokens),
                    sources.Count,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return new ChatAnswerDto(text, ended, sources, Searches(runs), new ChatTokensDto(runs.Sum(run => run.Tokens), input, output));
            }

            rounds++;
            List<ChatToolResult> results = [];
            foreach (var call in reply.ToolCalls)
            {
                if (call.Name != SearchTasksTool.Name)
                {
                    results.Add(new ChatToolResult(call.Id, """{"error":"unknown_tool","message":"Singura unealtă e search_tasks."}""", Failed: true));
                    continue;
                }

                var run = await search.RunAsync(call.Arguments, command.IncludeArchived, ct);
                if (run.IsFailure)
                {
                    return run.Error;
                }

                runs.Add(run.Value);
                results.Add(new ChatToolResult(call.Id, run.Value.Content, run.Value.Failed));
            }

            messages.Add(new ChatMessage.FromModel(reply));
            messages.Add(new ChatMessage.ToolResults(results));
        }
    }

    /// <summary>
    /// The tasks the text names by key, among those a search of this question gave back, in the order the text
    /// names them. A key the model wrote without having got it matches nothing here.
    /// </summary>
    private static List<ChatSourceDto> Sources(string text, IReadOnlyList<SearchToolRun> runs)
    {
        if (text.Length == 0)
        {
            return [];
        }

        return
        [
            .. runs.SelectMany(run => run.Tasks)
                .DistinctBy(task => task.Id)
                .Select(task => (Task: task, At: Named(text, task.Key)))
                .Where(found => found.At >= 0)
                .OrderBy(found => found.At)
                .Select(found => new ChatSourceDto(
                    found.Task.Id,
                    found.Task.Key,
                    found.Task.Title,
                    found.Task.ProjectId,
                    found.Task.ProjectKey,
                    found.Task.ProjectName,
                    found.Task.Archived)),
        ];
    }

    /// <summary>Where the text names the key as a whole: SUP-1 isn't named by SUP-12, nor by XSUP-1.</summary>
    private static int Named(string text, string key)
    {
        var match = Regex.Match(text, $@"(?<![\p{{L}}\p{{N}}-]){Regex.Escape(key)}(?![\p{{N}}])", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return match.Success ? match.Index : -1;
    }

    private static List<ChatSearchDto> Searches(IReadOnlyList<SearchToolRun> runs) =>
    [
        .. runs.Where(run => run.Filters is not null)
            .Select(run => new ChatSearchDto(
                run.Filters!.Query,
                run.Filters.Project,
                run.Filters.Person,
                run.Filters.From,
                run.Filters.To,
                run.Filters.Date,
                run.Filters.IncludeArchived,
                run.Tasks.Count)),
    ];
}
