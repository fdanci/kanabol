using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Domain.Search;

namespace Kanabol.Application.Features.Search.Commands.EmbedTasks;

/// <summary>
/// One run of the vectorization (SPEC sections 19.5 and 26.3), which EmbeddingsWorker sends every
/// Embeddings:Interval, without a user: the vectors of the tasks and comments that have none, whose text changed
/// or that another model made, BatchSize texts to a call.
/// </summary>
public sealed record EmbedTasksCommand(int BatchSize) : ICommand<EmbeddedTasks>;

/// <summary>
/// What a run did, in numbers only: the vectors saved of tasks and of comments, the calls, the tokens they used and
/// the texts cut to the model's limit.
/// </summary>
public sealed record EmbeddedTasks(int Tasks, int Comments, int Batches, int Tokens, int Shortened)
{
    public static EmbeddedTasks Nothing { get; } = new(0, 0, 0, 0, 0);

    /// <summary>Every vector saved, whatever its source.</summary>
    public int Vectors => Tasks + Comments;

    /// <summary>The run so far with one more batch of the given source.</summary>
    public EmbeddedTasks Add(EmbeddingSource source, int vectors, int tokens, int shortened) => new(
        Tasks + (source == EmbeddingSource.Task ? vectors : 0),
        Comments + (source == EmbeddingSource.Comment ? vectors : 0),
        Batches + 1,
        Tokens + tokens,
        Shortened + shortened);
}
