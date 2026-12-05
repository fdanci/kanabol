using Kanabol.Domain.Chat;
using Kanabol.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanabol.Infrastructure.Persistence.Configurations;

/// <summary>
/// chat_settings (SPEC section 25.2): one row, which the migration AddChatModels made, as work_schedules. The model
/// is an id of Chat:Models, text as on chat_calls; its version makes the second of two changes at once a conflict.
/// </summary>
public sealed class ChatSettingsConfiguration : IEntityTypeConfiguration<ChatSettings>
{
    public void Configure(EntityTypeBuilder<ChatSettings> builder)
    {
        builder.ToTable("chat_settings");
        builder.Property(settings => settings.DefaultModel).HasColumnType("text");
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(settings => settings.UpdatedById)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
