using Kanabol.Application.Abstractions;
using Kanabol.Domain.Search;
using Kanabol.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace Kanabol.Infrastructure.Search;

/// <summary>
/// The search's SQL (SPEC sections 19.6 and 26.6): the filters' ids go in as task_id IN (SELECT ...), each task keeps
/// its row nearest to the question, by embedding &lt;=&gt; the question, and the tasks come out nearest first, ties
/// by task. The context is the one IAppDbContext gives the handler, so the filters' query composes into this one.
/// </summary>
public sealed class TaskSearch(AppDbContext db) : ITaskSearch
{
    public async Task<IReadOnlyList<TaskDistance>> NearestAsync(
        IQueryable<Guid> taskIds,
        IReadOnlyList<float> question,
        string model,
        bool withFiles,
        int limit,
        CancellationToken ct)
    {
        // As a Vector in a local: a float[] would go out as real[], which <=> doesn't take.
        var vector = new Vector(question.ToArray());
        var ofModel = db.TaskEmbeddings.Where(row => row.Model == model);
        if (!withFiles)
        {
            ofModel = ofModel.Where(row => row.Source != EmbeddingSource.File);
        }

        // One statement: each task's nearest distance, grouped, the nearest tasks of those, then, for each of them,
        // the row at that distance, in a lateral subquery. EF can't order the tasks after taking each group's first row.
        return await ofModel
            .Where(row => taskIds.Contains(row.TaskId))
            .GroupBy(row => row.TaskId)
            .Select(task => new
            {
                TaskId = task.Key,
                Distance = task.Min(row => EF.Property<Vector>(row, nameof(TaskEmbedding.Embedding)).CosineDistance(vector)),
            })
            .OrderBy(task => task.Distance)
            .ThenBy(task => task.TaskId)
            .Take(limit)
            .Select(task => new
            {
                task.TaskId,
                task.Distance,
                Nearest = ofModel
                    .Where(row => row.TaskId == task.TaskId)
                    .OrderBy(row => EF.Property<Vector>(row, nameof(TaskEmbedding.Embedding)).CosineDistance(vector))
                    .ThenBy(row => row.Id)
                    .Select(row => new { row.Id, row.Source })
                    .First(),
            })
            .Select(task => new TaskDistance(task.TaskId, task.Distance, task.Nearest.Id, task.Nearest.Source))
            .ToListAsync(ct);
    }
}
