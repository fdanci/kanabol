using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanabol.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCommentAndFileEmbeddings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_task_embeddings_task_id_source",
                table: "task_embeddings");

            migrationBuilder.AddColumn<Guid>(
                name: "attachment_id",
                table: "task_embeddings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "chunk",
                table: "task_embeddings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "comment_id",
                table: "task_embeddings",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "attachment_texts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    attachment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "text", nullable: false),
                    chunks = table.Column<int>(type: "integer", nullable: false),
                    is_cut = table.Column<bool>(type: "boolean", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attachment_texts", x => x.id);
                    table.ForeignKey(
                        name: "fk_attachment_texts_attachments_attachment_id",
                        column: x => x.attachment_id,
                        principalTable: "attachments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_task_embeddings_task_id",
                table: "task_embeddings",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ux_task_embeddings_attachment_id_chunk",
                table: "task_embeddings",
                columns: new[] { "attachment_id", "chunk" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_task_embeddings_comment_id",
                table: "task_embeddings",
                column: "comment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_task_embeddings_task_id",
                table: "task_embeddings",
                column: "task_id",
                unique: true,
                filter: "source = 'Task'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_task_embeddings_source",
                table: "task_embeddings",
                sql: "(source = 'Task' AND comment_id IS NULL AND attachment_id IS NULL AND chunk IS NULL) OR (source = 'Comment' AND comment_id IS NOT NULL AND attachment_id IS NULL AND chunk IS NULL) OR (source = 'File' AND comment_id IS NULL AND attachment_id IS NOT NULL AND chunk >= 0)");

            migrationBuilder.CreateIndex(
                name: "ux_attachment_texts_attachment_id",
                table: "attachment_texts",
                column: "attachment_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_task_embeddings_attachments_attachment_id",
                table: "task_embeddings",
                column: "attachment_id",
                principalTable: "attachments",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_task_embeddings_comments_comment_id",
                table: "task_embeddings",
                column: "comment_id",
                principalTable: "comments",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_task_embeddings_attachments_attachment_id",
                table: "task_embeddings");

            migrationBuilder.DropForeignKey(
                name: "fk_task_embeddings_comments_comment_id",
                table: "task_embeddings");

            migrationBuilder.DropTable(
                name: "attachment_texts");

            migrationBuilder.DropIndex(
                name: "ix_task_embeddings_task_id",
                table: "task_embeddings");

            migrationBuilder.DropIndex(
                name: "ux_task_embeddings_attachment_id_chunk",
                table: "task_embeddings");

            migrationBuilder.DropIndex(
                name: "ux_task_embeddings_comment_id",
                table: "task_embeddings");

            migrationBuilder.DropIndex(
                name: "ux_task_embeddings_task_id",
                table: "task_embeddings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_task_embeddings_source",
                table: "task_embeddings");

            migrationBuilder.DropColumn(
                name: "attachment_id",
                table: "task_embeddings");

            migrationBuilder.DropColumn(
                name: "chunk",
                table: "task_embeddings");

            migrationBuilder.DropColumn(
                name: "comment_id",
                table: "task_embeddings");

            migrationBuilder.CreateIndex(
                name: "ux_task_embeddings_task_id_source",
                table: "task_embeddings",
                columns: new[] { "task_id", "source" },
                unique: true);
        }
    }
}
