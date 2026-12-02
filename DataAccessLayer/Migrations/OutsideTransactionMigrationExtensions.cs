using Microsoft.EntityFrameworkCore.Migrations;

namespace DataAccessLayer.Migrations;

// решение: индексы на больших таблицах строятся CONCURRENTLY вне транзакции миграции, чтобы не
// блокировать запись. Перед созданием индекс удаляется: прерванный CREATE INDEX CONCURRENTLY
// оставляет нерабочий (INVALID) индекс, и IF NOT EXISTS его бы не пересоздал. Так миграцию можно
// запустить заново после сбоя.
public static class OutsideTransactionMigrationExtensions
{
    public static void CreateIndexConcurrently(
        this MigrationBuilder migrationBuilder,
        string name,
        string definition,
        bool unique = false)
    {
        migrationBuilder.DropIndexConcurrently(name);
        migrationBuilder.RunOutsideTransaction(
            $"CREATE {(unique ? "UNIQUE " : "")}INDEX CONCURRENTLY \"{name}\" ON {definition}");
    }

    public static void DropIndexConcurrently(this MigrationBuilder migrationBuilder, string name)
    {
        migrationBuilder.RunOutsideTransaction($"DROP INDEX CONCURRENTLY IF EXISTS \"{name}\"");
    }

    public static void BackfillCancelledRefunds(this MigrationBuilder migrationBuilder, bool useSeats)
    {
        migrationBuilder.RunOutsideTransaction($"""
            DO $$
            DECLARE
                last_id bigint;
                batch_end bigint;
            BEGIN
                LOOP
                    WITH batch AS (
                        SELECT id FROM enrollments
                        WHERE (last_id IS NULL OR id > last_id)
                          AND status = 'cancelled' AND refunded_visits IS NULL
                        ORDER BY id LIMIT 10000
                    ), updated AS (
                        UPDATE enrollments e SET refunded_visits = {(useSeats ? "e.seats" : "0")}
                        FROM batch WHERE e.id = batch.id AND e.status = 'cancelled' AND e.refunded_visits IS NULL
                    )
                    SELECT max(id) INTO batch_end FROM batch;
                    EXIT WHEN batch_end IS NULL;
                    last_id := batch_end;
                    COMMIT;
                END LOOP;
            END $$
            """);
    }

    public static void RunOutsideTransaction(this MigrationBuilder migrationBuilder, string sql)
    {
        migrationBuilder.Sql(sql, suppressTransaction: true);
    }
}
