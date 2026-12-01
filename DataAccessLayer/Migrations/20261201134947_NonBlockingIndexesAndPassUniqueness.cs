using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations
{
    // решение: в миграции только операции вне транзакции, чтобы на больших таблицах не держать
    // блокировки: заполнение пачками, VALIDATE и индексы CONCURRENTLY. Если миграцию прервали,
    // её можно запустить снова: заполнение трогает только незаполненные строки, VALIDATE уже
    // проверенного ограничения ничего не делает, а индексы пересоздаются с нуля
    // (OutsideTransactionMigrationExtensions).
    /// <inheritdoc />
    public partial class NonBlockingIndexesAndPassUniqueness : Migration
    {
        private const int BackfillBatchSize = 10000;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // решение: отменённые брони сида не списывали посещения, то есть по балансу абонемента
            // возвращены целиком, поэтому refunded_visits = seats — как и в сидере. Заполняем
            // диапазонами id с COMMIT после каждого: короткие транзакции не держат строки и не
            // раздувают таблицу одним большим UPDATE.
            migrationBuilder.RunOutsideTransaction($"""
                DO $$
                DECLARE
                    batch_start bigint := 0;
                    max_id bigint;
                BEGIN
                    SELECT coalesce(max(id), 0) INTO max_id FROM enrollments;
                    WHILE batch_start < max_id LOOP
                        UPDATE enrollments
                        SET refunded_visits = seats
                        WHERE id > batch_start
                          AND id <= batch_start + {BackfillBatchSize}
                          AND status = 'cancelled'
                          AND refunded_visits IS NULL;
                        batch_start := batch_start + {BackfillBatchSize};
                        COMMIT;
                    END LOOP;
                END $$
                """);

            migrationBuilder.RunOutsideTransaction(
                "ALTER TABLE passes VALIDATE CONSTRAINT \"CK_passes_remaining_visits_non_negative\"");
            migrationBuilder.RunOutsideTransaction(
                "ALTER TABLE enrollments VALIDATE CONSTRAINT \"CK_enrollments_refunded_visits\"");
            migrationBuilder.RunOutsideTransaction(
                "ALTER TABLE enrollments VALIDATE CONSTRAINT \"CK_enrollments_seats_positive\"");
            migrationBuilder.RunOutsideTransaction(
                "ALTER TABLE enrollments VALIDATE CONSTRAINT \"CK_enrollments_status\"");

            migrationBuilder.CreateIndexConcurrently(
                "IX_enrollments_class_id_active",
                "enrollments (class_id) INCLUDE (seats, user_id) WHERE status = 'active'");
            migrationBuilder.CreateIndexConcurrently(
                "IX_classes_starts_at_id_not_cancelled",
                "classes (starts_at, id) WHERE NOT is_cancelled");
            migrationBuilder.CreateIndexConcurrently(
                "IX_classes_room_id_starts_at_id_not_cancelled",
                "classes (room_id, starts_at, id) WHERE NOT is_cancelled");
            migrationBuilder.CreateIndexConcurrently("UX_passes_user_id", "passes (user_id)", unique: true);

            migrationBuilder.DropIndexConcurrently("IX_passes_user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndexConcurrently("IX_passes_user_id", "passes (user_id)");
            migrationBuilder.DropIndexConcurrently("UX_passes_user_id");
            migrationBuilder.DropIndexConcurrently("IX_classes_room_id_starts_at_id_not_cancelled");
            migrationBuilder.DropIndexConcurrently("IX_classes_starts_at_id_not_cancelled");
            migrationBuilder.DropIndexConcurrently("IX_enrollments_class_id_active");
        }
    }
}
