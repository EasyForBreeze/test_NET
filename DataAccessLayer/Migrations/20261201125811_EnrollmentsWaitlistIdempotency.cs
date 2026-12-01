using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DataAccessLayer.Migrations
{
    /// <inheritdoc />
    public partial class EnrollmentsWaitlistIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // решение: в транзакции этой миграции только быстрые изменения схемы. Блокировки
            // ALTER TABLE держатся до конца транзакции, поэтому заполнение refunded_visits,
            // VALIDATE и индексы на больших таблицах вынесены в NonBlockingIndexesAndPassUniqueness.
            // lock_timeout не даёт ALTER TABLE ждать блокировку долго: пока он ждёт, за ним стоят
            // все запросы к таблице. Упавшую по таймауту миграцию можно просто запустить снова.
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s';");

            migrationBuilder.AddColumn<int>(
                name: "refunded_visits",
                table: "enrollments",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "idempotency_records",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    scope = table.Column<string>(type: "text", nullable: false),
                    key_hash = table.Column<string>(type: "text", nullable: false),
                    request_hash = table.Column<string>(type: "text", nullable: false),
                    response_body = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_idempotency_records", x => x.id);
                    table.ForeignKey(
                        name: "FK_idempotency_records_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "waitlist_entries",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    class_id = table.Column<long>(type: "bigint", nullable: false),
                    seats = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    resolved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    enrollment_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_waitlist_entries", x => x.id);
                    table.CheckConstraint("CK_waitlist_entries_seats_positive", "seats > 0");
                    table.CheckConstraint("CK_waitlist_entries_status", "status IN ('waiting', 'cancelled', 'promoted')");
                    table.ForeignKey(
                        name: "FK_waitlist_entries_classes_class_id",
                        column: x => x.class_id,
                        principalTable: "classes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_waitlist_entries_enrollments_enrollment_id",
                        column: x => x.enrollment_id,
                        principalTable: "enrollments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_waitlist_entries_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            // решение: CHECK на passes и enrollments добавляются NOT VALID — без проверки
            // существующих строк. Новые записи они проверяют сразу, а старые проверит VALIDATE
            // в следующей миграции, вне транзакции и без блокировки записи.
            AddCheckNotValid(migrationBuilder, "passes", "CK_passes_remaining_visits_non_negative", "remaining_visits >= 0");
            AddCheckNotValid(
                migrationBuilder,
                "enrollments",
                "CK_enrollments_refunded_visits",
                "(status = 'active' AND refunded_visits IS NULL) OR (status = 'cancelled' AND refunded_visits BETWEEN 0 AND seats)");
            AddCheckNotValid(migrationBuilder, "enrollments", "CK_enrollments_seats_positive", "seats > 0");
            AddCheckNotValid(migrationBuilder, "enrollments", "CK_enrollments_status", "status IN ('active', 'cancelled')");

            migrationBuilder.CreateIndex(
                name: "UX_idempotency_records_user_scope_key",
                table: "idempotency_records",
                columns: new[] { "user_id", "scope", "key_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_enrollment_id",
                table: "waitlist_entries",
                column: "enrollment_id");

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_class_queue",
                table: "waitlist_entries",
                columns: new[] { "class_id", "id" },
                filter: "status = 'waiting'");

            migrationBuilder.CreateIndex(
                name: "UX_waitlist_entries_user_class_waiting",
                table: "waitlist_entries",
                columns: new[] { "user_id", "class_id" },
                unique: true,
                filter: "status = 'waiting'");
        }

        private static void AddCheckNotValid(MigrationBuilder migrationBuilder, string table, string name, string sql)
        {
            migrationBuilder.Sql($"ALTER TABLE {table} ADD CONSTRAINT \"{name}\" CHECK ({sql}) NOT VALID;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "idempotency_records");

            migrationBuilder.DropTable(
                name: "waitlist_entries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_passes_remaining_visits_non_negative",
                table: "passes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_enrollments_refunded_visits",
                table: "enrollments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_enrollments_seats_positive",
                table: "enrollments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_enrollments_status",
                table: "enrollments");

            migrationBuilder.DropColumn(
                name: "refunded_visits",
                table: "enrollments");
        }
    }
}
