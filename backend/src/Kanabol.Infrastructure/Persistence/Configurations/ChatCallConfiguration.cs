using Kanabol.Domain.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanabol.Infrastructure.Persistence.Configurations;

/// <summary>
/// chat_calls (SPEC section 20.7): one row per call the chat model answered. The cost is a numeric with no limit
/// on its digits (section 23.3): the database keeps exactly the decimal it gets, however small.
/// </summary>
public sealed class ChatCallConfiguration : IEntityTypeConfiguration<ChatCall>
{
    public void Configure(EntityTypeBuilder<ChatCall> builder)
    {
        builder.Property(call => call.Model).HasColumnType("text");
        builder.Property(call => call.CostUsd).HasColumnType("numeric");
    }
}
