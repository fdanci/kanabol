using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Domain.Search;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Search.Commands.EmbedTasks;

/// <summary>
/// Makes the vectors that are missing or out of date (SPEC sections 19.5 and 26.3), the tasks' first, then the
/// comments': a text with no vector, one whose stored text is no longer the one it is now (TaskText composes a
/// task's), or one made by another model than Embeddings:Model. Archived tasks and their comments too, since the
/// search can take them in. The database finds them, in batches ordered by id; each batch is one call to the model
/// and one save, so a failed call keeps the batches before it, and the next run starts again from the first text
/// still to do. Each call the model answered gets a row in embedding_calls, with its tokens. A text over the model's
/// limit is cut by the model's Fit and the log names its task or comment. The logs hold numbers and ids, never a
/// text or a vector.
/// </summary>
public sealed class EmbedTasksCommandHandler(
    IAppDbContext db,
    IEmbeddingModel model,
    IOptions<EmbeddingsOptions> options,
    IClock clock,
    ILogger<EmbedTasksCommandHandler> logger) : ICommandHandler<EmbedTasksCommand, EmbeddedTasks>
{
    private EmbeddedTasks _done = EmbeddedTasks.Nothing;

    public async Task<Result<EmbeddedTasks>> Handle(EmbedTasksCommand command, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return EmbeddingErrors.TurnedOff;
        }

        _done = EmbeddedTasks.Nothing;
        if (!await EmbedAll(EmbeddingSource.Task, command.BatchSize, ct)
            || !await EmbedAll(EmbeddingSource.Comment, command.BatchSize, ct))
        {
            return EmbeddingErrors.ModelFailed;
        }

        logger.LogInformation(
            "The vectorization made {VectorCount} vectors in {BatchCount} batches, {TaskCount} of tasks and {CommentCount} of comments, with {TokenCount} tokens; {ShortenedCount} texts were cut to the model's limit",
            _done.Vectors,
            _done.Batches,
            _done.Tasks,
            _done.Comments,
            _done.Tokens,
            _done.Shortened);
        return _done;
    }

    /// <summary>Every text of one source that is due, a batch at a time; false when the model stopped answering.</summary>
    private async Task<bool> EmbedAll(EmbeddingSource source, int batchSize, CancellationToken ct)
    {
        Guid? after = null;
        while (true)
        {
            var batch = await Due(source, after).OrderBy(text => text.Id).Take(batchSize).ToListAsync(ct);
            if (batch.Count == 0)
            {
                return true;
            }

            // Each text at most once a run: one edited while its batch was at the model is still due, for the next run.
            after = batch[^1].Id;

            var sent = new List<string>(batch.Count);
            var shortened = 0;
            foreach (var text in batch)
            {
                var fitted = model.Fit(text.Text);
                if (fitted.Length < text.Text.Length)
                {
                    shortened++;
                    if (source == EmbeddingSource.Task)
                    {
                        logger.LogWarning("The text of task {TaskId} is over the model's limit: only its start goes to the model", text.Id);
                    }
                    else
                    {
                        logger.LogWarning("The text of comment {CommentId} is over the model's limit: only its start goes to the model", text.Id);
                    }
                }

                sent.Add(fitted);
            }

            EmbeddedTexts answer;
            try
            {
                answer = await model.EmbedAsync(sent, ct);
                if (answer.Vectors.Count != batch.Count)
                {
                    throw new EmbeddingFailedException($"The model answered {answer.Vectors.Count} vectors for {batch.Count} texts.");
                }
            }
            catch (EmbeddingFailedException failure)
            {
                // The message has the status, not the texts; the inner exception, with Azure's answer, stays out of the log.
                logger.LogWarning(
                    "The vectorization stopped at batch {BatchNumber}: {Reason} Saved before it: {VectorCount} vectors in {BatchCount} batches, {TokenCount} tokens",
                    _done.Batches + 1,
                    failure.Message,
                    _done.Vectors,
                    _done.Batches,
                    _done.Tokens);
                return false;
            }

            // Before the vectors, in a save of its own: a call the model answered used its tokens even when its
            // vectors then can't be saved.
            await Record(batch.Count, answer.Tokens, ct);
            await Save(source, batch, answer.Vectors, ct);
            _done = _done.Add(source, batch.Count, answer.Tokens, shortened);
            logger.LogDebug(
                "Vectorization batch {BatchNumber}: {VectorCount} vectors of {Source}, {TokenCount} tokens",
                _done.Batches,
                batch.Count,
                source,
                answer.Tokens);
        }
    }

    /// <summary>
    /// The texts of one source whose vector is missing or out of date, after the given id: the tasks' by their id,
    /// the comments' by theirs. The comparison is PostgreSQL's on the bytes, ro-x-icu being deterministic for the
    /// title, so a change of a single letter's case or accent counts.
    /// </summary>
    private IQueryable<DueText> Due(EmbeddingSource source, Guid? after)
    {
        var modelName = model.Name;
        IQueryable<DueText> texts;
        if (source == EmbeddingSource.Task)
        {
            texts = db.TaskItems.IgnoreQueryFilters()
                .Select(TaskText.Of)
                .Select(text => new DueText { Id = text.TaskId, TaskId = text.TaskId, Text = text.Text });
            texts = texts.Where(text => !db.TaskEmbeddings.Any(row => row.TaskId == text.Id
                && row.Source == EmbeddingSource.Task
                && row.Model == modelName
                && row.Content == text.Text));
        }
        else
        {
            texts = db.Comments.Select(comment => new DueText { Id = comment.Id, TaskId = comment.TaskId, Text = comment.Body });
            texts = texts.Where(text => !db.TaskEmbeddings.Any(row => row.CommentId == text.Id
                && row.Model == modelName
                && row.Content == text.Text));
        }

        return after is { } last ? texts.Where(text => text.Id > last) : texts;
    }

    /// <summary>The call, with the model's name, the tokens it answered and their cost at today's price; no text goes in its row.</summary>
    private async Task Record(int textCount, int tokens, CancellationToken ct)
    {
        var call = new EmbeddingCall(
            EmbeddingPurpose.Vectorization, model.Name, textCount, tokens, options.Value.CostOf(tokens), clock.UtcNow);
        db.EmbeddingCalls.Add(call);
        await db.SaveChangesAsync(ct);
        db.EmbeddingCalls.Entry(call).State = EntityState.Detached;
    }

    /// <summary>
    /// The batch's vectors in one save, with the whole text kept even when only its start was sent: the next run
    /// compares the text, so a cut one isn't sent again until it changes. The rows stop being tracked after the save,
    /// so a long run doesn't hold every vector it made.
    /// </summary>
    private async Task Save(EmbeddingSource source, List<DueText> batch, IReadOnlyList<IReadOnlyList<float>> vectors, CancellationToken ct)
    {
        var ids = batch.Select(text => text.Id).ToList();
        var rows = source == EmbeddingSource.Task
            ? await db.TaskEmbeddings
                .Where(row => row.Source == EmbeddingSource.Task && ids.Contains(row.TaskId))
                .ToDictionaryAsync(row => row.TaskId, ct)
            : await db.TaskEmbeddings
                .Where(row => row.CommentId != null && ids.Contains(row.CommentId.Value))
                .ToDictionaryAsync(row => row.CommentId!.Value, ct);

        var now = clock.UtcNow;
        for (var i = 0; i < batch.Count; i++)
        {
            var text = batch[i];
            if (rows.TryGetValue(text.Id, out var row))
            {
                row.Replace(text.Text, vectors[i], model.Name, now);
            }
            else
            {
                row = source == EmbeddingSource.Task
                    ? TaskEmbedding.OfTask(text.TaskId, text.Text, vectors[i], model.Name, now)
                    : TaskEmbedding.OfComment(text.TaskId, text.Id, text.Text, vectors[i], model.Name, now);
                db.TaskEmbeddings.Add(row);
                rows[text.Id] = row;
            }
        }

        await db.SaveChangesAsync(ct);
        foreach (var row in rows.Values)
        {
            db.TaskEmbeddings.Entry(row).State = EntityState.Detached;
        }
    }

    /// <summary>A text to vectorize: Id is the task's for a task's own text, the comment's for a comment.</summary>
    private sealed class DueText
    {
        public Guid Id { get; init; }

        public Guid TaskId { get; init; }

        public string Text { get; init; } = "";
    }
}
