using Kanabol.Domain.Search;
using Kanabol.Domain.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanabol.Infrastructure.Persistence.Configurations;

/// <summary>attachment_texts (SPEC section 26.5): one row per file read for the search, gone with the file.</summary>
public sealed class AttachmentTextConfiguration : IEntityTypeConfiguration<AttachmentText>
{
    public void Configure(EntityTypeBuilder<AttachmentText> builder)
    {
        builder.Property(row => row.State).HasConversion<string>();
        builder.HasIndex(row => row.AttachmentId).IsUnique().HasDatabaseName("ux_attachment_texts_attachment_id");
        builder.HasOne<Attachment>().WithMany().HasForeignKey(row => row.AttachmentId).OnDelete(DeleteBehavior.Cascade);
    }
}
