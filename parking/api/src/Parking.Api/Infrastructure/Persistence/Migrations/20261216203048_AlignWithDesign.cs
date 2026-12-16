using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlignWithDesign : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_log");

            migrationBuilder.DropIndex(
                name: "IX_parking_orders_status_expires_at",
                table: "parking_orders");

            migrationBuilder.AddColumn<DateTime>(
                name: "next_check_at",
                table: "parking_orders",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_url",
                table: "parking_orders",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "refund_idempotency_key",
                table: "parking_orders",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "merchant_order_id",
                table: "inbox_events",
                type: "varchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "status_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    session_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    entity_type = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    entity_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    from_status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    to_status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    source = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    details = table.Column<string>(type: "text", nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    occurred_at = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_status_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_status_history_parking_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "parking_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.InsertData(
                table: "zones",
                columns: new[] { "id", "code", "currency", "is_active", "kind", "name", "time_zone_id" },
                values: new object[] { new Guid("10000000-0000-0000-0000-000000000005"), "AIRP", "EUR", true, "LOCATION", "Airport car park", "Europe/Belgrade" });

            migrationBuilder.InsertData(
                table: "tariffs",
                columns: new[] { "id", "currency", "days", "price", "time_from", "time_to", "unit_minutes", "zone_id" },
                values: new object[] { new Guid("20000000-0000-0000-0000-000000000006"), "EUR", 127, 2m, new TimeOnly(7, 0, 0), new TimeOnly(21, 0, 0), 60, new Guid("10000000-0000-0000-0000-000000000005") });

            migrationBuilder.InsertData(
                table: "zone_rules",
                columns: new[] { "zone_id", "billing_days", "billing_end", "billing_start", "extension_allowed", "max_extension_minutes", "max_extensions", "max_minutes", "min_minutes", "step_minutes" },
                values: new object[] { new Guid("10000000-0000-0000-0000-000000000005"), 127, new TimeOnly(21, 0, 0), new TimeOnly(7, 0, 0), true, 120, 2, 240, 30, 30 });

            migrationBuilder.CreateIndex(
                name: "IX_parking_orders_refund_idempotency_key",
                table: "parking_orders",
                column: "refund_idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parking_orders_status_next_check_at",
                table: "parking_orders",
                columns: new[] { "status", "next_check_at" });

            migrationBuilder.CreateIndex(
                name: "IX_status_history_session_id",
                table: "status_history",
                column: "session_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "status_history");

            migrationBuilder.DropIndex(
                name: "IX_parking_orders_refund_idempotency_key",
                table: "parking_orders");

            migrationBuilder.DropIndex(
                name: "IX_parking_orders_status_next_check_at",
                table: "parking_orders");

            migrationBuilder.DeleteData(
                table: "tariffs",
                keyColumn: "id",
                keyValue: new Guid("20000000-0000-0000-0000-000000000006"));

            migrationBuilder.DeleteData(
                table: "zone_rules",
                keyColumn: "zone_id",
                keyValue: new Guid("10000000-0000-0000-0000-000000000005"));

            migrationBuilder.DeleteData(
                table: "zones",
                keyColumn: "id",
                keyValue: new Guid("10000000-0000-0000-0000-000000000005"));

            migrationBuilder.DropColumn(
                name: "next_check_at",
                table: "parking_orders");

            migrationBuilder.DropColumn(
                name: "payment_url",
                table: "parking_orders");

            migrationBuilder.DropColumn(
                name: "refund_idempotency_key",
                table: "parking_orders");

            migrationBuilder.DropColumn(
                name: "merchant_order_id",
                table: "inbox_events");

            migrationBuilder.CreateTable(
                name: "audit_log",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    action = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    actor = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    details = table.Column<string>(type: "text", nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    entity = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    hash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    occurred_at = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    prev_hash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_log", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_parking_orders_status_expires_at",
                table: "parking_orders",
                columns: new[] { "status", "expires_at" });
        }
    }
}
