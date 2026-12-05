using Kanabol.Domain.Search;

namespace Kanabol.Application.Abstractions;

/// <summary>
/// The search by meaning in SQL (SPEC sections 19.6 and 26.6): the tasks nearest to a question's vector, among those
/// the filters let through, by pgvector's cosine distance, each task once, by its text nearest to the question: its
/// title and description, a comment or a chunk of a file, the files' only when asked. The filters are the caller's
/// LINQ, and the implementation adds the distance in the same query, since only Infrastructure knows pgvector. Only
/// the vectors of the model given are compared.
/// </summary>
public interface ITaskSearch
{
    Task<IReadOnlyList<TaskDistance>> NearestAsync(
        IQueryable<Guid> taskIds,
        IReadOnlyList<float> question,
        string model,
        bool withFiles,
        int limit,
        CancellationToken ct);
}

/// <summary>
/// A task found, by the row of task_embeddings nearest to the question, and its source. The distance is 0 for the
/// same meaning, larger as the texts drift apart; at most 2.
/// </summary>
public sealed record TaskDistance(Guid TaskId, double Distance, Guid EmbeddingId, EmbeddingSource Source);
