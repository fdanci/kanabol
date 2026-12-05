using Kanabol.Domain.Common;

namespace Kanabol.Domain.Search;

/// <summary>
/// The vector of a text from a task, for the search by meaning (SPEC sections 19.2 and 26.5): the task's title and
/// description, one of its comments or a chunk of one of its files, gone with the task, the comment or the file. It
/// keeps the text it was made from and the model that made it, so a changed text or another model in the
/// configuration tells which rows to make again. The vector is a plain list of numbers here; only the EF
/// configuration knows pgvector's type, so the domain stays free of it.
/// </summary>
public sealed class TaskEmbedding : Entity
{
    private TaskEmbedding(
        Guid taskId,
        EmbeddingSource source,
        Guid? commentId,
        Guid? attachmentId,
        int? chunk,
        string content,
        IReadOnlyList<float> embedding,
        string model,
        DateTimeOffset embeddedAt)
    {
        TaskId = taskId;
        Source = source;
        CommentId = commentId;
        AttachmentId = attachmentId;
        Chunk = chunk;
        Replace(content, embedding, model, embeddedAt);
    }

    private TaskEmbedding()
    {
    }

    public Guid TaskId { get; private set; }

    public EmbeddingSource Source { get; private set; }

    /// <summary>The comment, for a row of a comment only.</summary>
    public Guid? CommentId { get; private set; }

    /// <summary>The file, for a row of a file only.</summary>
    public Guid? AttachmentId { get; private set; }

    /// <summary>The chunk's number in its file, from 0, for a row of a file only.</summary>
    public int? Chunk { get; private set; }

    /// <summary>
    /// The text when the vector was made, whole even when the model got only its start (SPEC section 19.5): it's what
    /// a later run compares with the text now. A file's chunk is kept too, so another model can make its vector again
    /// without reading the file.
    /// </summary>
    public string Content { get; private set; } = null!;

    /// <summary>Its length is the model's: the column has no fixed one, since each row keeps its model.</summary>
    public IReadOnlyList<float> Embedding { get; private set; } = [];

    /// <summary>The model's name, not the deployment's: a renamed deployment doesn't make the vectors again.</summary>
    public string Model { get; private set; } = null!;

    public DateTimeOffset EmbeddedAt { get; private set; }

    /// <summary>The vector of a task's title and description.</summary>
    public static TaskEmbedding OfTask(Guid taskId, string content, IReadOnlyList<float> embedding, string model, DateTimeOffset embeddedAt) =>
        new(taskId, EmbeddingSource.Task, null, null, null, content, embedding, model, embeddedAt);

    /// <summary>The vector of one comment's body.</summary>
    public static TaskEmbedding OfComment(
        Guid taskId,
        Guid commentId,
        string content,
        IReadOnlyList<float> embedding,
        string model,
        DateTimeOffset embeddedAt) =>
        new(taskId, EmbeddingSource.Comment, commentId, null, null, content, embedding, model, embeddedAt);

    /// <summary>The vector of one chunk of a file's text, numbered from 0.</summary>
    public static TaskEmbedding OfFile(
        Guid taskId,
        Guid attachmentId,
        int chunk,
        string content,
        IReadOnlyList<float> embedding,
        string model,
        DateTimeOffset embeddedAt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(chunk);
        return new(taskId, EmbeddingSource.File, null, attachmentId, chunk, content, embedding, model, embeddedAt);
    }

    /// <summary>The vector made again, for a changed text or another model.</summary>
    public void Replace(string content, IReadOnlyList<float> embedding, string model, DateTimeOffset embeddedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        ArgumentNullException.ThrowIfNull(embedding);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        if (embedding.Count == 0)
        {
            throw new ArgumentException("A vector has at least one number.", nameof(embedding));
        }

        Content = content;

        // A copy: the caller's list can't change the vector afterwards.
        Embedding = [.. embedding];
        Model = model;
        EmbeddedAt = embeddedAt;
    }
}
