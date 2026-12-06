using System.Diagnostics;
using System.Text.RegularExpressions;
using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Application.Features.Auth;
using Kanabol.Application.Features.Chat.Tools;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Settings;
using Kanabol.Domain.Authorization;
using Kanabol.Domain.Chat;
using Kanabol.Domain.Search;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Chat.Commands.AskChat;

/// <summary>
/// The tool loop (SPEC sections 20.2 and 21.1), for chat.use, checked on the endpoint. The model is asked with the
/// instructions, the question and the tools; while it asks for tools, the application runs every one it asked for
/// and sends all the results back in one message, until it writes an answer or has asked Chat:MaxToolRounds times.
/// The tools are the ones registered, each picked by the name a call gives; the loop doesn't know what any of them
/// does, and a name none of them has goes back as a failed result. The model never touches the database: it asks,
/// and this code runs. Each call the model answered is recorded with its tokens and cost, at once, so a later failure
/// doesn't lose it. The sources are set here, from the tasks the tools gave back, not by the model. People's names
/// don't reach the model (SPEC section 22): the question and every tool's result go to it with aliases, and the
/// arguments of its calls and its answer come back with the names. The logs hold numbers and the tools' own names,
/// never a text. An answered question is saved with what its asker got, however it ended, in the conversation named
/// or in a new one (SPEC section 23.1), and a failure saves nothing. A question in a started conversation goes to the
/// model after the conversation's last HistoryQuestions questions with their answers, as context, under the same
/// aliases (section 26.7); the sources and the figures still come only from this question's tools.
/// The saved question keeps the sum of what its calls cost (section 23.2); the calls' rows don't point to it. Once
/// this month's calls reach Chat:MonthlyLimitUsd, a question is refused before anything (section 23.5). Every round
/// goes to one model of Chat:Models (section 25.3): the one chosen for a new conversation, with chat.choose_model, or
/// the default; a started conversation's own, or the default when it has none or its model left the list (section
/// 25.4).
/// </summary>
public sealed class AskChatCommandHandler(
    IChatModel model,
    IEnumerable<IChatTool> tools,
    IAppDbContext db,
    IOptions<ChatOptions> options,
    ChatMonthlyLimit monthlyLimit,
    IOptions<ScheduleOptions> schedule,
    IClock clock,
    ICurrentUser currentUser,
    ILogger<AskChatCommandHandler> logger) : ICommandHandler<AskChatCommand, ChatAnswerDto>
{
    /// <summary>How many of a conversation's last questions go to the model before a new one (SPEC section 26.7).</summary>
    public const int HistoryQuestions = 5;

    private const string UnknownTool = "unknown";

    public async Task<Result<ChatAnswerDto>> Handle(AskChatCommand command, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return ChatErrors.TurnedOff;
        }

        // After the chat off, since the list is checked only with it on, and before the limit, the conversation and any
        // call to a model (SPEC section 25.4). The permission comes from the token, as for the archived tasks.
        ChatModelOptions? requested = null;
        if (command.Model is not null)
        {
            if (!currentUser.HasPermission(Permissions.ChatChooseModel))
            {
                logger.LogWarning("User {RefusedUserId} chose a chat model without {Permission}", currentUser.Id, Permissions.ChatChooseModel);
                return AuthErrors.PermissionRequired;
            }

            requested = options.Value.Find(command.Model);
            if (requested is null)
            {
                return Error.Validation(new Dictionary<string, string[]>
                {
                    [nameof(AskChatCommand.Model)] = ["This model isn't among the chat models of the server's configuration."],
                });
            }
        }

        // Before any call to a model and before anything is saved (SPEC section 23.5). A question that starts under
        // the limit runs to its end, so a month can go over it by one question's calls at most.
        var month = await monthlyLimit.ReadAsync(ct);
        if (month.Reached)
        {
            logger.LogInformation(
                "The chat refused a question: this month's calls cost {CostUsd} dollars, at or over the monthly limit of {LimitUsd}",
                month.CostUsd,
                month.LimitUsd);
            return ChatErrors.MonthlyLimitReached;
        }

        // Before any call to a model: a conversation that isn't the asker's costs nothing to refuse. Someone else's
        // reads as one that doesn't exist (SPEC section 23.1).
        var askedAt = clock.UtcNow;
        ChatConversation? conversation = null;
        if (command.ConversationId is { } conversationId)
        {
            var owner = currentUser.Id;
            conversation = await db.ChatConversations.SingleOrDefaultAsync(found => found.Id == conversationId && found.UserId == owner, ct);
            if (conversation is null)
            {
                return ChatErrors.ConversationNotFound;
            }
        }

        // Every round of the question goes to this model, with its effort, and each call costs its prices (SPEC section
        // 25.3). A started conversation whose model left the list takes the default, and keeps it once the question is
        // saved (section 25.4).
        var chosen = requested
            ?? options.Value.Find(conversation?.Model)
            ?? await db.DefaultChatModel(options.Value, ct);
        var started = Stopwatch.GetTimestamp();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, schedule.Value.Zone()).DateTime);
        var instructions = ChatInstructions.For(today);

        // People's names stay here (SPEC section 22): the model gets an alias in place of each, in the history, the
        // question and every tool's result, and the tools and the person get the names back. The tools know nothing of
        // it. The history is hidden first, oldest first, so the aliases are numbered from the start of the request.
        var earlier = conversation is null ? [] : await Earlier(conversation.Id, ct);
        var aliases = new ChatAliases(await db.Users.Select(user => user.DisplayName).ToListAsync(ct));
        List<ChatTurn> history = [.. earlier.Select(turn => new ChatTurn(aliases.Hide(turn.Question), aliases.Hide(turn.Answer)))];
        List<ChatMessage> messages = [new ChatMessage.FromPerson(aliases.Hide(command.Question))];
        List<ChatTool> offered = [.. tools.Select(tool => tool.Definition)];
        var byName = tools.ToDictionary(tool => tool.Definition.Name, StringComparer.Ordinal);
        List<ToolRun> runs = [];
        Dictionary<string, int> asked = [];
        var (rounds, input, output, cacheWritten, cacheRead) = (0, 0, 0, 0, 0);
        var chatCost = 0m;

        while (true)
        {
            ChatReply reply;
            try
            {
                reply = await model.AskAsync(new ChatRequest(chosen.Id, chosen.Effort, instructions, history, messages, offered), ct);
            }
            catch (ChatFailedException failure)
            {
                // The message has the status, never the conversation; the exception inside it may quote the request, so it stays out.
                logger.LogWarning("The chat model {Model} failed after {RoundCount} tool rounds: {Reason}", chosen.Id, rounds, failure.Message);
                return ChatErrors.ModelFailed;
            }

            // Each kind of token at its own price, the prompt cache's apart (SPEC section 23.3). The person gets every
            // token the model read as one number, whatever it cost: the cache changes the price, not what was read.
            var callCost = chosen.CostOf(reply.InputTokens, reply.OutputTokens, reply.CacheWriteTokens, reply.CacheReadTokens);
            db.ChatCalls.Add(new ChatCall(
                reply.Model,
                reply.InputTokens,
                reply.OutputTokens,
                reply.CacheWriteTokens,
                reply.CacheReadTokens,
                callCost,
                clock.UtcNow));
            await db.SaveChangesAsync(ct);
            input += reply.ReadTokens;
            output += reply.OutputTokens;
            cacheWritten += reply.CacheWriteTokens;
            cacheRead += reply.CacheReadTokens;
            chatCost += callCost;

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
                var text = ended is ChatOutcome.Answered or ChatOutcome.CutShort ? aliases.Show(reply.Text) : "";
                var sources = Sources(text, runs);
                var searches = Searches(runs);
                var figures = Figures(runs);
                var tokens = new ChatTokensDto(runs.Sum(run => run.SearchTokens), input, output);
                // The sum of the very calls written above, each at its own price, so it matches their rows.
                var cost = chatCost + runs.Sum(run => run.SearchCostUsd);
                conversation = await Save(conversation, command, chosen.Id, text, ended, sources, searches, figures, tokens, cost, askedAt, ct);
                logger.LogInformation(
                    "The chat ended as {Outcome} on {Model} after {RoundCount} tool rounds, {SearchCount} searches and {FigureCount} calls for figures, with {InputTokens} tokens read, {CacheReadTokens} of them from the prompt cache and {CacheWriteTokens} into it, and {OutputTokens} written, {SearchTokens} for the searches, costing {CostUsd} dollars, {SourceCount} sources, in {ElapsedMs:0} ms, after {HistoryCount} earlier questions; tools asked for: {ToolCalls}; {AliasCount} names went as aliases",
                    ended,
                    chosen.Id,
                    rounds,
                    runs.Count(run => run.Search is not null),
                    runs.Count(run => run.Figures is not null),
                    input,
                    cacheRead,
                    cacheWritten,
                    output,
                    runs.Sum(run => run.SearchTokens),
                    cost,
                    sources.Count,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    history.Count,
                    string.Join(' ', asked.OrderBy(tool => tool.Key, StringComparer.Ordinal).Select(tool => $"{tool.Key}:{tool.Value}")),
                    aliases.Count);
                return new ChatAnswerDto(text, ended, sources, searches, figures, tokens, conversation.Id, new ChatModelDto(chosen.Id, chosen.Name));
            }

            rounds++;
            List<ChatToolResult> results = [];
            foreach (var call in reply.ToolCalls)
            {
                if (!byName.TryGetValue(call.Name, out var tool))
                {
                    // A name the model made up may quote what a person wrote, so the log counts it without it.
                    asked[UnknownTool] = asked.GetValueOrDefault(UnknownTool) + 1;
                    results.Add(new ChatToolResult(
                        call.Id,
                        ToolJson.Write(new { error = "unknown_tool", message = $"Nu există unealta asta. Uneltele sunt: {string.Join(", ", byName.Keys)}." }),
                        Failed: true));
                    continue;
                }

                asked[call.Name] = asked.GetValueOrDefault(call.Name) + 1;
                // The tool runs on the names; what the model wrote stays as it wrote it, for the next round.
                var run = await tool.RunAsync(aliases.ShowJson(call.Arguments), command.IncludeArchived, ct);
                if (run.IsFailure)
                {
                    return run.Error;
                }

                runs.Add(run.Value);
                results.Add(new ChatToolResult(call.Id, aliases.HideJson(run.Value.Content), run.Value.Failed));
            }

            messages.Add(new ChatMessage.FromModel(reply));
            messages.Add(new ChatMessage.ToolResults(results));
        }
    }

    /// <summary>
    /// The conversation's last HistoryQuestions questions, oldest first, as their asker wrote and got them, the names
    /// included (SPEC section 26.7). One without text, a round limit or a refusal, takes its place among them and
    /// doesn't go; a cut answer goes with its start. Nothing else of a question goes: no search, figure or source.
    /// </summary>
    private async Task<List<ChatTurn>> Earlier(Guid conversationId, CancellationToken ct)
    {
        var last = await db.ChatQuestions
            .Where(question => question.ConversationId == conversationId)
            .OrderByDescending(question => question.AskedAt)
            .ThenByDescending(question => question.Id)
            .Take(HistoryQuestions)
            .Select(question => new ChatTurn(question.Question, question.Answer))
            .ToListAsync(ct);
        last.Reverse();
        return [.. last.Where(turn => turn.Answer.Length > 0)];
    }

    /// <summary>
    /// The answered question, saved with what its asker gets back, the names and not the aliases, into the
    /// conversation named or into a new one, which it starts (SPEC section 23.1), with the model it was asked on. A
    /// started conversation that had another model, or none, keeps this one from now on (section 25.4). The calls to
    /// the models are saved already, so a failure here loses none of them.
    /// </summary>
    private async Task<ChatConversation> Save(
        ChatConversation? conversation,
        AskChatCommand command,
        string model,
        string text,
        ChatOutcome outcome,
        IReadOnlyList<ChatSourceDto> sources,
        IReadOnlyList<ChatSearchDto> searches,
        IReadOnlyList<ChatFiguresDto> figures,
        ChatTokensDto tokens,
        decimal cost,
        DateTimeOffset askedAt,
        CancellationToken ct)
    {
        var question = new ChatQuestion(
            command.Question,
            command.IncludeArchived,
            text,
            outcome,
            SavedLists.Write(sources),
            SavedLists.Write(searches),
            SavedLists.Write(figures),
            tokens.Search,
            tokens.Input,
            tokens.Output,
            cost,
            askedAt,
            model);
        if (conversation is null)
        {
            conversation = new ChatConversation(currentUser.Id, question);
            db.ChatConversations.Add(conversation);
        }
        else
        {
            if (conversation.Model != model)
            {
                conversation.MoveTo(model);
            }

            conversation.Add(question);
        }

        await db.SaveChangesAsync(ct);
        return conversation;
    }

    /// <summary>
    /// The tasks the text names by key, among those a tool of this question gave back, in the order the text names
    /// them: found by a search, brought by their key, listed as over their estimate (SPEC section 21.6), or asked
    /// about by the estimate or found like it (section 27.5). A key
    /// the model wrote without having got it matches nothing here. Each says where the searches found it: by its
    /// text nearest to them all, which is the task's own when FoundIn is null (section 26.6).
    /// </summary>
    private static List<ChatSourceDto> Sources(string text, IReadOnlyList<ToolRun> runs)
    {
        if (text.Length == 0)
        {
            return [];
        }

        return
        [
            .. runs.SelectMany(run => run.Tasks)
                .GroupBy(task => task.Id)
                .Select(same => (Task: same.First(), Nearest: same.Where(task => task.Distance is not null).MinBy(task => task.Distance)))
                .Select(found => (found.Task, found.Nearest, At: Named(text, found.Task.Key)))
                .Where(found => found.At >= 0)
                .OrderBy(found => found.At)
                .Select(found => new ChatSourceDto(
                    found.Task.Id,
                    found.Task.Key,
                    found.Task.Title,
                    found.Task.ProjectId,
                    found.Task.ProjectKey,
                    found.Task.ProjectName,
                    found.Task.Archived,
                    FoundInDto.From(found.Nearest?.FoundIn))),
        ];
    }

    /// <summary>Where the text names the key as a whole: SUP-1 isn't named by SUP-12, nor by XSUP-1.</summary>
    private static int Named(string text, string key)
    {
        var match = Regex.Match(text, $@"(?<![\p{{L}}\p{{N}}-]){Regex.Escape(key)}(?![\p{{N}}])", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return match.Success ? match.Index : -1;
    }

    /// <summary>The figures the model got, in the order it asked for them; a call that ran nothing isn't one.</summary>
    private static List<ChatFiguresDto> Figures(IReadOnlyList<ToolRun> runs) =>
    [
        .. runs.Where(run => run.Figures is not null)
            .Select(run => new ChatFiguresDto(
                run.Figures!.Kind,
                run.Figures.Project,
                run.Figures.Person,
                run.Figures.From,
                run.Figures.To,
                run.Figures.By,
                run.Figures.Task,
                run.Figures.Text,
                run.Figures.Similar)),
    ];

    private static List<ChatSearchDto> Searches(IReadOnlyList<ToolRun> runs) =>
    [
        .. runs.Where(run => run.Search is not null)
            .Select(run => new ChatSearchDto(
                run.Search!.Query,
                run.Search.Project,
                run.Search.Person,
                run.Search.From,
                run.Search.To,
                run.Search.Date,
                run.Search.IncludeArchived,
                run.Tasks.Count,
                run.Tasks.Count(task => task.FoundIn?.Kind == EmbeddingSource.Comment),
                run.Tasks.Count(task => task.FoundIn?.Kind == EmbeddingSource.File))),
    ];
}
