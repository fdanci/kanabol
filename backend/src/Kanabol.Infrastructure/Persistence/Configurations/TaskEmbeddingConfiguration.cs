using Kanabol.Domain.Search;
using Kanabol.Domain.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pgvector;

namespace Kanabol.Infrastructure.Persistence.Configurations;

/// <summary>
/// task_embeddings (SPEC sections 19.2 and 26.5). The vector goes to pgvector's vector type through a converter, so
/// the domain keeps a plain list. No index on the vectors: the search filters on the columns first.
/// </summary>
public sealed class TaskEmbeddingConfiguration : IEntityTypeConfiguration<TaskEmbedding>
{
    public void Configure(EntityTypeBuilder<TaskEmbedding> builder)
    {
        builder.Property(row => row.Source).HasConversion<string>();
        builder.Property(row => row.Content).HasColumnType("text");
        builder.Property(row => row.Model).HasColumnType("text");

        // vector with no length: the length is the model's, and each row keeps its model.
        builder.Property(row => row.Embedding)
            .HasColumnType("vector")
            .HasConversion(
                list => new Vector(list.ToArray()),
                vector => vector.ToArray(),
                new ValueComparer<IReadOnlyList<float>>(
                    (left, right) => left!.SequenceEqual(right!),
                    list => list.Aggregate(0, (hash, number) => HashCode.Combine(hash, number)),
                    list => list.ToArray()));

        // Each source has its own columns: a task's row neither, a comment's its comment, a file's its file and chunk.
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_task_embeddings_source",
            "(source = 'Task' AND comment_id IS NULL AND attachment_id IS NULL AND chunk IS NULL)"
            + " OR (source = 'Comment' AND comment_id IS NOT NULL AND attachment_id IS NULL AND chunk IS NULL)"
            + " OR (source = 'File' AND comment_id IS NULL AND attachment_id IS NOT NULL AND chunk >= 0)"));

        // One row per task's own text, per comment and per chunk of a file.
        // Two indexes on task_id need names of their own in the model, and the naming convention would rename them.
        builder.HasIndex(row => row.TaskId, "TaskText").IsUnique().HasFilter("source = 'Task'").HasDatabaseName("ux_task_embeddings_task_id");
        builder.HasIndex(row => row.CommentId).IsUnique().HasDatabaseName("ux_task_embeddings_comment_id");
        builder.HasIndex(row => new { row.AttachmentId, row.Chunk }).IsUnique().HasDatabaseName("ux_task_embeddings_attachment_id_chunk");

        // The foreign key's own, over every source: the unique one above has the tasks' rows only.
        builder.HasIndex(row => row.TaskId, "Task").HasDatabaseName("ix_task_embeddings_task_id");

        builder.HasOne<TaskItem>().WithMany().HasForeignKey(row => row.TaskId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Comment>().WithMany().HasForeignKey(row => row.CommentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Attachment>().WithMany().HasForeignKey(row => row.AttachmentId).OnDelete(DeleteBehavior.Cascade);
    }
}
