using Kanabol.Domain.Search;

namespace Kanabol.Domain.Tests.Search;

/// <summary>
/// The vector of a text from a task (SPEC sections 19.2 and 26.5): it keeps the text, the vector and the model, copies
/// the vector it gets, and refuses an empty text, vector or model. A task's own row has neither comment nor file, a
/// comment's has its comment, a file's its file and its chunk. Replace makes it again in place.
/// </summary>
public sealed class TaskEmbeddingTests
{
    private static readonly Guid _task = Guid.CreateVersion7();
    private static readonly DateTimeOffset _now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_KeepsTheTextTheVectorAndTheModel()
    {
        var row = TaskEmbedding.OfTask(_task, "Raport lunar\n\nPentru client", [0.1f, -0.2f, 0.3f], "text-embedding-3-small", _now);

        row.Should().BeEquivalentTo(new
        {
            TaskId = _task,
            Source = EmbeddingSource.Task,
            Content = "Raport lunar\n\nPentru client",
            Model = "text-embedding-3-small",
            EmbeddedAt = _now,
        });
        row.Embedding.Should().Equal(0.1f, -0.2f, 0.3f);
    }

    [Fact]
    public void Create_CopiesTheVector_SoTheCallerCantChangeItAfterwards()
    {
        float[] numbers = [1f, 2f];

        var row = TaskEmbedding.OfTask(_task, "Text", numbers, "model", _now);
        numbers[0] = 9f;

        row.Embedding.Should().Equal(1f, 2f);
    }

    [Theory]
    [InlineData("", "model")]
    [InlineData("  ", "model")]
    [InlineData("Text", "")]
    [InlineData("Text", " ")]
    public void Create_WithoutATextOrAModel_Throws(string content, string model)
    {
        var create = () => TaskEmbedding.OfTask(_task, content, [1f], model, _now);

        create.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_WithAnEmptyVector_Throws()
    {
        var create = () => TaskEmbedding.OfTask(_task, "Text", [], "model", _now);

        create.Should().Throw<ArgumentException>().WithParameterName("embedding");
    }

    [Fact]
    public void Replace_WithAnotherTextAndModel_KeepsTheRowAndChangesTheRest()
    {
        var row = TaskEmbedding.OfTask(_task, "Vechi", [1f, 0f], "model-a", _now);
        var id = row.Id;

        row.Replace("Nou", [0f, 1f, 0f], "model-b", _now.AddHours(1));

        row.Should().BeEquivalentTo(new { Id = id, TaskId = _task, Content = "Nou", Model = "model-b", EmbeddedAt = _now.AddHours(1) });
        row.Embedding.Should().Equal(0f, 1f, 0f);
    }

    [Fact]
    public void OfComment_KeepsTheComment_AndNoFile()
    {
        var comment = Guid.CreateVersion7();

        var row = TaskEmbedding.OfComment(_task, comment, "Merge doar din rețea.", [1f], "model", _now);

        row.Should().BeEquivalentTo(new
        {
            TaskId = _task,
            Source = EmbeddingSource.Comment,
            CommentId = (Guid?)comment,
            AttachmentId = (Guid?)null,
            Chunk = (int?)null,
            Content = "Merge doar din rețea.",
        });
    }

    [Fact]
    public void OfFile_KeepsTheFileAndTheChunk_AndRefusesANegativeChunk()
    {
        var file = Guid.CreateVersion7();

        var row = TaskEmbedding.OfFile(_task, file, 3, "Bucata a patra.", [1f], "model", _now);
        var negative = () => TaskEmbedding.OfFile(_task, file, -1, "Text", [1f], "model", _now);

        row.Should().BeEquivalentTo(new
        {
            Source = EmbeddingSource.File,
            CommentId = (Guid?)null,
            AttachmentId = (Guid?)file,
            Chunk = (int?)3,
        });
        negative.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void OfTask_HasNeitherCommentNorFile()
    {
        var row = TaskEmbedding.OfTask(_task, "Titlu", [1f], "model", _now);

        row.Should().BeEquivalentTo(new { CommentId = (Guid?)null, AttachmentId = (Guid?)null, Chunk = (int?)null });
    }
}
