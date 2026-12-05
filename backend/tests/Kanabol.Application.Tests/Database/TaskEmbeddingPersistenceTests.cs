using Kanabol.Domain.Authorization;
using Kanabol.Domain.Search;
using Kanabol.Domain.Tasks;
using Kanabol.Tests.Shared.Builders;
using Kanabol.Tests.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace Kanabol.Application.Tests.Database;

/// <summary>
/// task_embeddings on a real PostgreSQL with pgvector (SPEC sections 19.2 and 26.5): a vector goes in and comes back
/// the same, whatever its length; one row for a task's own text and one per comment; a row goes with its task and a
/// comment's with its comment; each source has only its own columns; and the cosine distance orders the rows in
/// SQL, with the question given as a Vector.
/// </summary>
public sealed class TaskEmbeddingPersistenceTests(PostgresFixture postgres) : PostgresTest(postgres)
{
    private static readonly DateTimeOffset _now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly float[] _east = [1f, 0f];

    [Fact]
    public async Task Save_ThenRead_GivesTheSameVector_WhateverItsLength()
    {
        var (first, second) = await TwoTasks();
        float[] small = [.. Enumerable.Range(0, 1536).Select(i => i / 1536f)];
        await Save(
            TaskEmbedding.OfTask(first.Id, "Raport lunar", small, "text-embedding-3-small", _now),
            TaskEmbedding.OfTask(second.Id, "Imprimanta", [0.5f, -0.25f, 1f], "another-model", _now));

        await using var read = Postgres.CreateContext();
        var rows = await read.TaskEmbeddings.ToDictionaryAsync(row => row.TaskId);

        rows[first.Id].Embedding.Should().Equal(small);
        rows[first.Id].Should().BeEquivalentTo(new { Content = "Raport lunar", Model = "text-embedding-3-small", EmbeddedAt = _now, Source = EmbeddingSource.Task });
        rows[second.Id].Embedding.Should().Equal(0.5f, -0.25f, 1f);
    }

    [Fact]
    public async Task Replace_IsSavedOverTheSameRow()
    {
        var (task, _) = await TwoTasks();
        var row = TaskEmbedding.OfTask(task.Id, "Vechi", [1f, 0f], "model-a", _now);
        await Save(row);

        await using (var db = Postgres.CreateContext())
        {
            var stored = await db.TaskEmbeddings.SingleAsync();
            stored.Replace("Nou", [0f, 1f, 0f], "model-b", _now.AddHours(1));
            await db.SaveChangesAsync();
        }

        await using var read = Postgres.CreateContext();
        var after = await read.TaskEmbeddings.SingleAsync();
        after.Should().BeEquivalentTo(new { row.Id, Content = "Nou", Model = "model-b" });
        after.Embedding.Should().Equal(0f, 1f, 0f);
    }

    [Fact]
    public async Task ASecondRow_ForTheSameTasksOwnText_IsRefused()
    {
        var (task, _) = await TwoTasks();
        await Save(TaskEmbedding.OfTask(task.Id, "Unu", [1f], "model", _now));

        var second = () => Save(TaskEmbedding.OfTask(task.Id, "Doi", [1f], "model", _now));

        (await second.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>().Which.ConstraintName.Should().Be("ux_task_embeddings_task_id");
    }

    [Fact]
    public async Task TheRow_GoesWithItsTask()
    {
        var (task, other) = await TwoTasks();
        await Save(
            TaskEmbedding.OfTask(task.Id, "Unu", [1f], "model", _now),
            TaskEmbedding.OfTask(other.Id, "Doi", [1f], "model", _now));

        // Nothing in the app deletes a task (it's archived, SPEC section 5.1), but the row mustn't outlive one.
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM task_history_entries WHERE task_id = {task.Id}");
            await db.Database.ExecuteSqlAsync($"DELETE FROM task_assignees WHERE task_id = {task.Id}");
            await db.Database.ExecuteSqlAsync($"DELETE FROM task_items WHERE id = {task.Id}");
        }

        await using var read = Postgres.CreateContext();
        (await read.TaskEmbeddings.Select(row => row.TaskId).ToListAsync()).Should().Equal(other.Id);
    }

    [Fact]
    public async Task ATasksOwnRowAndItsComments_LiveTogether_OneRowPerComment()
    {
        var (task, _) = await TwoTasks();
        var first = await ACommentOn(task);
        var second = await ACommentOn(task);
        await Save(
            TaskEmbedding.OfTask(task.Id, "Titlu", [1f], "model", _now),
            TaskEmbedding.OfComment(task.Id, first.Id, "Unu", [1f], "model", _now),
            TaskEmbedding.OfComment(task.Id, second.Id, "Doi", [1f], "model", _now));

        var again = () => Save(TaskEmbedding.OfComment(task.Id, first.Id, "Trei", [1f], "model", _now));

        (await again.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>().Which.ConstraintName.Should().Be("ux_task_embeddings_comment_id");
    }

    [Fact]
    public async Task ACommentsRow_GoesWithItsComment_AndWithItsTask()
    {
        var (task, other) = await TwoTasks();
        var gone = await ACommentOn(task);
        var kept = await ACommentOn(other);
        await Save(
            TaskEmbedding.OfComment(task.Id, gone.Id, "Unu", [1f], "model", _now),
            TaskEmbedding.OfComment(other.Id, kept.Id, "Doi", [1f], "model", _now));

        // Nothing in the app deletes a comment (SPEC section 10), but its vector mustn't outlive one.
        await using (var db = Postgres.CreateContext())
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM comments WHERE id = {gone.Id}");
        }

        await using var read = Postgres.CreateContext();
        (await read.TaskEmbeddings.Select(row => row.CommentId).ToListAsync()).Should().Equal(kept.Id);
    }

    [Theory]
    [InlineData("Task", true, false)]
    [InlineData("Comment", false, false)]
    [InlineData("Comment", true, true)]
    [InlineData("File", true, false)]
    public async Task ARowWithAnotherSourcesColumns_IsRefused(string source, bool withComment, bool withChunk)
    {
        var (task, _) = await TwoTasks();
        var comment = await ACommentOn(task);
        Guid? commentId = withComment ? comment.Id : null;
        int? chunk = withChunk ? 0 : null;

        await using var db = Postgres.CreateContext();
        var insert = () => db.Database.ExecuteSqlAsync(
            $"INSERT INTO task_embeddings (id, task_id, source, comment_id, chunk, content, embedding, model, embedded_at) VALUES ({Guid.CreateVersion7()}, {task.Id}, {source}, {commentId}, {chunk}, 'Text', '[1]'::vector, 'model', {_now})");

        (await insert.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("ck_task_embeddings_source");
    }

    [Fact]
    public async Task CosineDistance_OrdersTheRowsInSql_WithTheQuestionAsAVector()
    {
        var (near, far) = await TwoTasks();
        await Save(
            TaskEmbedding.OfTask(near.Id, "Aproape", [1f, 0.1f], "model", _now),
            TaskEmbedding.OfTask(far.Id, "Departe", [0f, 1f], "model", _now));

        // As a Vector in a local: a float[] would go out as real[], which <=> doesn't take.
        var question = new Vector(_east);
        await using var read = Postgres.CreateContext();
        var query = read.TaskEmbeddings
            .Select(row => new { row.TaskId, Distance = EF.Property<Vector>(row, nameof(TaskEmbedding.Embedding)).CosineDistance(question) })
            .OrderBy(row => row.Distance);
        var rows = await query.ToListAsync();

        query.ToQueryString().Should().Contain("<=>");
        rows.Select(row => row.TaskId).Should().Equal(near.Id, far.Id);
        rows[0].Distance.Should().BeApproximately(1 - (1 / Math.Sqrt(1.01)), 1e-6);
        rows[1].Distance.Should().BeApproximately(1, 1e-6);
    }

    private async Task<(TaskItem First, TaskItem Second)> TwoTasks()
    {
        var role = new Role("Member", isSystem: false);
        var owner = new UserBuilder().InRole(role).Build();
        var project = new ProjectBuilder().OwnedBy(owner).Build();
        var first = new TaskItemBuilder().InProject(project).CreatedBy(owner).Build();
        var second = new TaskItemBuilder().InProject(project).CreatedBy(owner).WithNumber(2).Build();

        await using var db = Postgres.CreateContext();
        db.AddRange(role, owner, project, first, second);
        await db.SaveChangesAsync();
        return (first, second);
    }

    private async Task<Comment> ACommentOn(TaskItem task)
    {
        await using var db = Postgres.CreateContext();
        var comment = new Comment(task.Id, await db.Users.Select(user => user.Id).FirstAsync(), "Un comentariu");
        db.Comments.Add(comment);
        await db.SaveChangesAsync();
        return comment;
    }

    private async Task Save(params TaskEmbedding[] rows)
    {
        await using var db = Postgres.CreateContext();
        db.TaskEmbeddings.AddRange(rows);
        await db.SaveChangesAsync();
    }
}
