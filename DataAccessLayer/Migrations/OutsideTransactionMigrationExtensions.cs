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

    public static void RunOutsideTransaction(this MigrationBuilder migrationBuilder, string sql)
    {
        migrationBuilder.Sql(sql, suppressTransaction: true);
    }
}
