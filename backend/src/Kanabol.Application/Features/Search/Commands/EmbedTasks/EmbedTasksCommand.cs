using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Domain.Search;

namespace Kanabol.Application.Features.Search.Commands.EmbedTasks;

/// <summary>
/// One run of the vectorization (SPEC sections 19.5, 26.3 and 26.4), which EmbeddingsWorker sends every
/// Embeddings:Interval, without a user: the vectors of the tasks and comments that have none, whose text changed
/// or that another model made, BatchSize texts to a call; with Embeddings:FilesEnabled, the files' chunks another
/// model made, then the files not read yet, in chunks.
/// </summary>
public sealed record EmbedTasksCommand(int BatchSize) : ICommand<EmbeddedTasks>;

/// <summary>
/// What a run did, in numbers only: the vectors saved of tasks, of comments and of files' chunks, the calls, the
/// tokens they used, the texts cut to the model's limit and the files read, whatever came out of them.
/// </summary>
public sealed record EmbeddedTasks(int Tasks, int Comments, int Batches, int Tokens, int Shortened, int Chunks = 0, int Files = 0)
{
    public static EmbeddedTasks Nothing { get; } = new(0, 0, 0, 0, 0);

    /// <summary>Every vector saved, whatever its source.</summary>
    public int Vectors => Tasks + Comments + Chunks;

    /// <summary>The run so far with one more batch of the given source.</summary>
    public EmbeddedTasks Add(EmbeddingSource source, int vectors, int tokens, int shortened) => this with
    {
        Tasks = Tasks + (source == EmbeddingSource.Task ? vectors : 0),
        Comments = Comments + (source == EmbeddingSource.Comment ? vectors : 0),
        Chunks = Chunks + (source == EmbeddingSource.File ? vectors : 0),
        Batches = Batches + 1,
        Tokens = Tokens + tokens,
        Shortened = Shortened + shortened,
    };

    /// <summary>The run so far with one more file read, and what its chunks' calls did.</summary>
    public EmbeddedTasks Add(EmbeddedTasks file) => new(
        Tasks + file.Tasks,
        Comments + file.Comments,
        Batches + file.Batches,
        Tokens + file.Tokens,
        Shortened + file.Shortened,
        Chunks + file.Chunks,
        Files + 1);
}
