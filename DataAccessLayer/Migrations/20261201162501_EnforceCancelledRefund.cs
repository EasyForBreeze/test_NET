using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations
{
    /// <inheritdoc />
    public partial class EnforceCancelledRefund : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndexConcurrently("IX_idempotency_records_created_at");
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s'");
            migrationBuilder.Sql("""
                ALTER TABLE enrollments
                    DROP CONSTRAINT "CK_enrollments_refunded_visits",
                    ADD CONSTRAINT "CK_enrollments_refunded_visits" CHECK (
                        (status = 'active' AND refunded_visits IS NULL) OR
                        (status = 'cancelled' AND refunded_visits IS NOT NULL AND refunded_visits BETWEEN 0 AND seats)
                    ) NOT VALID
                """);

            // решение: для старого NULL сохраняем прежний ответ API (0), не меняя баланс абонемента.
            migrationBuilder.BackfillCancelledRefunds(useSeats: false);
            migrationBuilder.RunOutsideTransaction("""
                ALTER TABLE enrollments VALIDATE CONSTRAINT "CK_enrollments_refunded_visits"
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s'");
            migrationBuilder.Sql("""
                ALTER TABLE enrollments
                    DROP CONSTRAINT "CK_enrollments_refunded_visits",
                    ADD CONSTRAINT "CK_enrollments_refunded_visits" CHECK (
                        (status = 'active' AND refunded_visits IS NULL) OR
                        (status = 'cancelled' AND refunded_visits BETWEEN 0 AND seats)
                    ) NOT VALID
                """);
            migrationBuilder.RunOutsideTransaction("""
                ALTER TABLE enrollments VALIDATE CONSTRAINT "CK_enrollments_refunded_visits"
                """);

            migrationBuilder.CreateIndexConcurrently("IX_idempotency_records_created_at", "idempotency_records (created_at)");
        }
    }
}
