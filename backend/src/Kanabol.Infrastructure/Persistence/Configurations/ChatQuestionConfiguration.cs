using Kanabol.Domain.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanabol.Infrastructure.Persistence.Configurations;

/// <summary>
/// chat_questions (SPEC section 23.1). The sources, searches and figures are jsonb, so PostgreSQL refuses a text
/// that isn't JSON; nothing queries inside them, they come back whole with their question. jsonb keeps the content,
/// not the spelling: keys may come back in another order and without the spaces. The cost is a numeric with no
/// limit on its digits, as on the calls (section 23.3).
/// </summary>
public sealed class ChatQuestionConfiguration : IEntityTypeConfiguration<ChatQuestion>
{
    public void Configure(EntityTypeBuilder<ChatQuestion> builder)
    {
        builder.Property(question => question.Question).HasMaxLength(ChatQuestion.MaxQuestionLength);
        builder.Property(question => question.Answer).HasColumnType("text");
        builder.Property(question => question.Outcome).HasConversion<string>();
        builder.Property(question => question.Sources).HasColumnType("jsonb");
        builder.Property(question => question.Searches).HasColumnType("jsonb");
        builder.Property(question => question.Figures).HasColumnType("jsonb");
        builder.Property(question => question.CostUsd).HasColumnType("numeric");
        builder.Property(question => question.Model).HasColumnType("text");
    }
}
