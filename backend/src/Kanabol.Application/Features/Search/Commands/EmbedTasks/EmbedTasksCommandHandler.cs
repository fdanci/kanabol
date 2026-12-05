using Kanabol.Application.Abstractions;
using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;
using Kanabol.Domain.Search;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kanabol.Application.Features.Search.Commands.EmbedTasks;

/// <summary>
/// Makes the vectors that are missing or out of date (SPEC sections 19.5, 26.3 and 26.4), the tasks' first, then the
/// comments': a text with no vector, one whose stored text is no longer the one it is now (TaskText composes a
/// task's), or one made by another model than Embeddings:Model. Archived tasks and their comments too, since the
/// search can take them in. The database finds them, in batches ordered by id; each batch is one call to the model
/// and one save, so a failed call keeps the batches before it, and the next run starts again from the first text
/// still to do. With Embeddings:FilesEnabled, then the files' chunks another model made, from the text kept in their
/// rows, and the files of the kinds FileKinds reads that have no row in attachment_texts yet: each read once,
/// through IFileText, cut into FileChunks, at most Embeddings:MaxFileChunks of them, and saved whole, its chunks
/// with its attachment_texts row, so a file whose calls failed is read again at the next run. Each call the model
/// answered gets a row in embedding_calls, with its tokens. A text over the model's limit is cut by the model's Fit
/// and the log names its task, comment or file. The logs hold numbers and ids, never a text, a file's name or a
/// vector.
/// </summary>
public sealed class EmbedTasksCommandHandler(
    IAppDbContext db,
    IEmbeddingModel model,
    IFileStorage storage,
    IFileText fileText,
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
            || !await EmbedAll(EmbeddingSource.Comment, command.BatchSize, ct)
            || (options.Value.FilesEnabled
                && (!await EmbedAll(EmbeddingSource.File, command.BatchSize, ct) || !await ReadFiles(command.BatchSize, ct))))
        {
            return EmbeddingErrors.ModelFailed;
        }

        logger.LogInformation(
            "The vectorization made {VectorCount} vectors in {BatchCount} batches, {TaskCount} of tasks, {CommentCount} of comments and {ChunkCount} of files' chunks, with {TokenCount} tokens; {FileCount} files were read and {ShortenedCount} texts were cut to the model's limit",
            _done.Vectors,
            _done.Batches,
            _done.Tasks,
            _done.Comments,
            _done.Chunks,
            _done.Tokens,
            _done.Files,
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

            var kind = source switch
            {
                EmbeddingSource.Task => "task",
                EmbeddingSource.Comment => "comment",
                _ => "file chunk",
            };
            var sent = batch.Select(text => Fitted(text.Text, kind, text.Id)).ToList();
            var shortened = Shortened(sent, batch.Select(text => text.Text).ToList());
            var answer = await Call(sent, _done.Batches + 1, ct);
            if (answer is null)
            {
                return false;
            }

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
    /// The files not read yet, a page of them at a time, each read and vectorized whole; false when the model
    /// stopped answering.
    /// </summary>
    private async Task<bool> ReadFiles(int batchSize, CancellationToken ct)
    {
        Guid? after = null;
        while (true)
        {
            var files = await Unread(after).OrderBy(file => file.Id).Take(batchSize).ToListAsync(ct);
            if (files.Count == 0)
            {
                return true;
            }

            after = files[^1].Id;
            foreach (var file in files)
            {
                if (!await ReadFile(file, batchSize, ct))
                {
                    return false;
                }
            }
        }
    }

    /// <summary>
    /// One file: its text, its chunks and their vectors, BatchSize to a call, then the chunks and the file's
    /// attachment_texts row in one save. A file without text or that can't be read gets only its row, and the log
    /// names it by id.
    /// </summary>
    private async Task<bool> ReadFile(UnreadFile file, int batchSize, CancellationToken ct)
    {
        var maxChunks = options.Value.MaxFileChunks;
        var read = await TextOf(file, maxChunks, ct);
        var chunks = read.State == AttachmentTextState.Read ? FileChunks.Split(read.Text) : [];
        if (read.State == AttachmentTextState.Read && chunks.Count == 0)
        {
            read = TextOfFile.NoText;
        }

        var isCut = read.IsCut || chunks.Count > maxChunks;
        chunks = [.. chunks.Take(maxChunks)];
        switch (read.State)
        {
            case AttachmentTextState.NoText:
                logger.LogInformation("The file {AttachmentId} has no text: it stays out of the search", file.Id);
                break;
            case AttachmentTextState.Unreadable:
                logger.LogWarning("The file {AttachmentId} can't be read, {Problem}: it stays out of the search", file.Id, read.Problem);
                break;
            default:
                if (isCut)
                {
                    logger.LogWarning("The file {AttachmentId} is longer than {ChunkCount} chunks: only its start goes into the search", file.Id, maxChunks);
                }

                break;
        }

        var done = EmbeddedTasks.Nothing;
        var vectors = new List<IReadOnlyList<float>>(chunks.Count);
        foreach (var batch in chunks.Chunk(batchSize))
        {
            var sent = batch.Select(chunk => Fitted(chunk, "a chunk of file", file.Id)).ToList();
            var shortened = Shortened(sent, batch);
            var answer = await Call(sent, _done.Batches + done.Batches + 1, ct);
            if (answer is null)
            {
                return false;
            }

            vectors.AddRange(answer.Vectors);
            done = done.Add(EmbeddingSource.File, batch.Length, answer.Tokens, shortened);
        }

        var now = clock.UtcNow;
        var rows = chunks.Select((chunk, number) => TaskEmbedding.OfFile(file.TaskId, file.Id, number, chunk, vectors[number], model.Name, now)).ToList();
        var text = new AttachmentText(file.Id, read.State, chunks.Count, isCut, now);
        db.TaskEmbeddings.AddRange(rows);
        db.AttachmentTexts.Add(text);
        await db.SaveChangesAsync(ct);
        foreach (var row in rows)
        {
            db.TaskEmbeddings.Entry(row).State = EntityState.Detached;
        }

        db.AttachmentTexts.Entry(text).State = EntityState.Detached;
        _done = _done.Add(done);
        return true;
    }

    /// <summary>The file's text, up to what its chunks can hold; a file the storage no longer has can't be read.</summary>
    private async Task<TextOfFile> TextOf(UnreadFile file, int maxChunks, CancellationToken ct)
    {
        Stream content;
        try
        {
            content = await storage.OpenReadAsync(file.StorageKey, ct);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return TextOfFile.Unreadable("it isn't in the storage");
        }

        await using (content)
        {
            return await fileText.ReadAsync(content, file.FileName, maxChunks * FileChunks.Size, ct);
        }
    }

    /// <summary>
    /// The text as it goes to the model: its start, when it's over the model's limit, which the log says with the
    /// kind of text and its id: a task's, a comment's, a file chunk's row or the file whose chunk it is.
    /// </summary>
    private string Fitted(string text, string kind, Guid id)
    {
        var fitted = model.Fit(text);
        if (fitted.Length < text.Length)
        {
            logger.LogWarning("The text of {TextKind} {TextId} is over the model's limit: only its start goes to the model", kind, id);
        }

        return fitted;
    }

    private static int Shortened(IReadOnlyList<string> sent, IReadOnlyList<string> texts) =>
        sent.Where((fitted, i) => fitted.Length < texts[i].Length).Count();

    /// <summary>
    /// One call to the model, recorded with its tokens once it answered, in a save of its own before the vectors: a
    /// call the model answered used its tokens even when its vectors then can't be saved. Null when it failed.
    /// </summary>
    private async Task<EmbeddedTexts?> Call(List<string> sent, int batchNumber, CancellationToken ct)
    {
        EmbeddedTexts answer;
        try
        {
            answer = await model.EmbedAsync(sent, ct);
            if (answer.Vectors.Count != sent.Count)
            {
                throw new EmbeddingFailedException($"The model answered {answer.Vectors.Count} vectors for {sent.Count} texts.");
            }
        }
        catch (EmbeddingFailedException failure)
        {
            // The message has the status, not the texts; the inner exception, with Azure's answer, stays out of the log.
            logger.LogWarning(
                "The vectorization stopped at batch {BatchNumber}: {Reason} Saved before it: {VectorCount} vectors in {BatchCount} batches, {TokenCount} tokens",
                batchNumber,
                failure.Message,
                _done.Vectors,
                _done.Batches,
                _done.Tokens);
            return null;
        }

        await Record(sent.Count, answer.Tokens, ct);
        return answer;
    }

    /// <summary>
    /// The texts of one source whose vector is missing or out of date, after the given id: the tasks' by their id,
    /// the comments' by theirs, and the files' chunks another model made by their row's, from the text kept there.
    /// The comparison is PostgreSQL's on the bytes, ro-x-icu being deterministic for the title, so a change of a
    /// single letter's case or accent counts.
    /// </summary>
    private IQueryable<DueText> Due(EmbeddingSource source, Guid? after)
    {
        var modelName = model.Name;
        var texts = source switch
        {
            EmbeddingSource.Task => db.TaskItems.IgnoreQueryFilters()
                .Select(TaskText.Of)
                .Select(text => new DueText { Id = text.TaskId, TaskId = text.TaskId, Text = text.Text })
                .Where(text => !db.TaskEmbeddings.Any(row => row.TaskId == text.Id
                    && row.Source == EmbeddingSource.Task
                    && row.Model == modelName
                    && row.Content == text.Text)),
            EmbeddingSource.Comment => db.Comments
                .Select(comment => new DueText { Id = comment.Id, TaskId = comment.TaskId, Text = comment.Body })
                .Where(text => !db.TaskEmbeddings.Any(row => row.CommentId == text.Id
                    && row.Model == modelName
                    && row.Content == text.Text)),
            _ => db.TaskEmbeddings
                .Where(row => row.Source == EmbeddingSource.File && row.Model != modelName)
                .Select(row => new DueText { Id = row.Id, TaskId = row.TaskId, Text = row.Content }),
        };

        return after is { } last ? texts.Where(text => text.Id > last) : texts;
    }

    /// <summary>
    /// The files of the kinds FileKinds reads, by the extension of their name in lower case, with no row in
    /// attachment_texts, after the given id; a file of a task archived too, as its comments.
    /// </summary>
    private IQueryable<UnreadFile> Unread(Guid? after)
    {
        // PostgreSQL runs this as lower() and LIKE, which take no culture and no comparison to give.
#pragma warning disable CA1304, CA1311, CA1862
        var files = db.Attachments.Where(attachment => !db.AttachmentTexts.Any(text => text.AttachmentId == attachment.Id)
            && (attachment.FileName.ToLower().EndsWith(FileKinds.Txt)
                || attachment.FileName.ToLower().EndsWith(FileKinds.Md)
                || attachment.FileName.ToLower().EndsWith(FileKinds.Pdf)
                || attachment.FileName.ToLower().EndsWith(FileKinds.Docx)));
#pragma warning restore CA1304, CA1311, CA1862
        if (after is { } last)
        {
            files = files.Where(attachment => attachment.Id > last);
        }

        return files.Select(attachment => new UnreadFile
        {
            Id = attachment.Id,
            TaskId = attachment.TaskId,
            FileName = attachment.FileName,
            StorageKey = attachment.StorageKey,
        });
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
    /// compares the text, so a cut one isn't sent again until it changes. A file's chunk always has its row, which
    /// only changes model. The rows stop being tracked after the save, so a long run doesn't hold every vector it made.
    /// </summary>
    private async Task Save(EmbeddingSource source, List<DueText> batch, IReadOnlyList<IReadOnlyList<float>> vectors, CancellationToken ct)
    {
        var ids = batch.Select(text => text.Id).ToList();
        var rows = source switch
        {
            EmbeddingSource.Task => await db.TaskEmbeddings
                .Where(row => row.Source == EmbeddingSource.Task && ids.Contains(row.TaskId))
                .ToDictionaryAsync(row => row.TaskId, ct),
            EmbeddingSource.Comment => await db.TaskEmbeddings
                .Where(row => row.CommentId != null && ids.Contains(row.CommentId.Value))
                .ToDictionaryAsync(row => row.CommentId!.Value, ct),
            _ => await db.TaskEmbeddings.Where(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, ct),
        };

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

    /// <summary>
    /// A text to vectorize: Id is the task's for a task's own text, the comment's for a comment, the row's for a
    /// file's chunk.
    /// </summary>
    private sealed class DueText
    {
        public Guid Id { get; init; }

        public Guid TaskId { get; init; }

        public string Text { get; init; } = "";
    }

    /// <summary>A file to read, with what finds it in the storage and tells its kind.</summary>
    private sealed class UnreadFile
    {
        public Guid Id { get; init; }

        public Guid TaskId { get; init; }

        public string FileName { get; init; } = "";

        public string StorageKey { get; init; } = "";
    }
}
