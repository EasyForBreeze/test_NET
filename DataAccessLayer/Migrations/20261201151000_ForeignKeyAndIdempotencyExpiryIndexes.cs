using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations
{
    /// <inheritdoc />
    public partial class ForeignKeyAndIdempotencyExpiryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndexConcurrently("IX_waitlist_entries_user_id", "waitlist_entries (user_id)");
            migrationBuilder.CreateIndexConcurrently("IX_waitlist_entries_class_id", "waitlist_entries (class_id)");
            migrationBuilder.CreateIndexConcurrently(
                "IX_idempotency_records_created_at",
                "idempotency_records (created_at)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndexConcurrently("IX_idempotency_records_created_at");
            migrationBuilder.DropIndexConcurrently("IX_waitlist_entries_class_id");
            migrationBuilder.DropIndexConcurrently("IX_waitlist_entries_user_id");
        }
    }
}
