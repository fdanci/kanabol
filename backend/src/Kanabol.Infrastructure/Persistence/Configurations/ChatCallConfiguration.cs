using Kanabol.Domain.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanabol.Infrastructure.Persistence.Configurations;

public sealed class ChatCallConfiguration : IEntityTypeConfiguration<ChatCall>
{
    public void Configure(EntityTypeBuilder<ChatCall> builder) =>
        builder.Property(call => call.Model).HasColumnType("text");
}
