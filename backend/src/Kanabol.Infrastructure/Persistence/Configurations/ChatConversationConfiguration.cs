using Kanabol.Domain.Chat;
using Kanabol.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanabol.Infrastructure.Persistence.Configurations;

/// <summary>
/// chat_conversations (SPEC section 23.1). The list of someone's conversations reads by owner, the latest first,
/// so the index is on both. A user is never deleted, only deactivated, so the owner's key restricts.
/// </summary>
public sealed class ChatConversationConfiguration : IEntityTypeConfiguration<ChatConversation>
{
    public void Configure(EntityTypeBuilder<ChatConversation> builder)
    {
        builder.Property(conversation => conversation.Title).HasMaxLength(ChatConversation.MaxTitleLength);
        builder.Property(conversation => conversation.Model).HasColumnType("text");
        builder.HasOne<User>().WithMany().HasForeignKey(conversation => conversation.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(conversation => new { conversation.UserId, conversation.LastAskedAt })
            .HasDatabaseName("ix_chat_conversations_user_id_last_asked_at");

        // Its questions go with it: a conversation is deleted whole (SPEC section 23.1).
        builder.HasMany(conversation => conversation.Questions)
            .WithOne()
            .HasForeignKey(question => question.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(conversation => conversation.Questions).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
