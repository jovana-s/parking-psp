using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Parking.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "audit_log",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    occurred_at = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    actor = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    action = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    entity = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    details = table.Column<string>(type: "text", nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    prev_hash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    hash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_log", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "inbox_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    event_id = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    psp_transaction_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    event_type = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    received_at = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    processed_at = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inbox_events", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    email = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    password_hash = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    full_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "zones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    code = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    kind = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    time_zone_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    is_active = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_zones", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "notification_settings",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    minutes_before = table.Column<int>(type: "int", nullable: false),
                    email_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    in_app_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_settings", x => x.user_id);
                    table.ForeignKey(
                        name: "FK_notification_settings_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "vehicles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    plate = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    label = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vehicles", x => x.id);
                    table.ForeignKey(
                        name: "FK_vehicles_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "tariffs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    zone_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    days = table.Column<int>(type: "int", nullable: false),
                    time_from = table.Column<TimeOnly>(type: "time(6)", nullable: false),
                    time_to = table.Column<TimeOnly>(type: "time(6)", nullable: false),
                    price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    unit_minutes = table.Column<int>(type: "int", nullable: false),
                    currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tariffs", x => x.id);
                    table.ForeignKey(
                        name: "FK_tariffs_zones_zone_id",
                        column: x => x.zone_id,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "zone_rules",
                columns: table => new
                {
                    zone_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    min_minutes = table.Column<int>(type: "int", nullable: false),
                    max_minutes = table.Column<int>(type: "int", nullable: false),
                    step_minutes = table.Column<int>(type: "int", nullable: false),
                    billing_start = table.Column<TimeOnly>(type: "time(6)", nullable: false),
                    billing_end = table.Column<TimeOnly>(type: "time(6)", nullable: false),
                    billing_days = table.Column<int>(type: "int", nullable: false),
                    extension_allowed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    max_extensions = table.Column<int>(type: "int", nullable: false),
                    max_extension_minutes = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_zone_rules", x => x.zone_id);
                    table.ForeignKey(
                        name: "FK_zone_rules_zones_zone_id",
                        column: x => x.zone_id,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "parking_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    vehicle_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    zone_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    starts_at = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ends_at = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    extensions_count = table.Column<int>(type: "int", nullable: false),
                    version = table.Column<int>(type: "int", nullable: false),
                    open_vehicle_key = table.Column<Guid>(type: "char(36)", nullable: true, computedColumnSql: "CASE WHEN `status` IN ('PENDING', 'ACTIVE') THEN `vehicle_id` END", stored: true, collation: "ascii_general_ci"),
                    created_at = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parking_sessions", x => x.id);
                    table.ForeignKey(
                        name: "FK_parking_sessions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_parking_sessions_vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_parking_sessions_zones_zone_id",
                        column: x => x.zone_id,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "parking_orders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    merchant_order_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    session_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    order_type = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    duration_minutes = table.Column<int>(type: "int", nullable: false),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    idempotency_key = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    psp_transaction_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    global_transaction_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    expires_at = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    paid_at = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    refund_status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parking_orders", x => x.id);
                    table.ForeignKey(
                        name: "FK_parking_orders_parking_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "parking_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "scheduled_notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    session_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    user_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    notify_at = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    session_ends_at = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    sent_at = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    read_at = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scheduled_notifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_scheduled_notifications_parking_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "parking_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_scheduled_notifications_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "session_extensions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    session_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    order_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    added_minutes = table.Column<int>(type: "int", nullable: false),
                    ends_at_before = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ends_at_after = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    initiated_at = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    resolved_at = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    pending_session_key = table.Column<Guid>(type: "char(36)", nullable: true, computedColumnSql: "CASE WHEN `status` = 'PENDING' THEN `session_id` END", stored: true, collation: "ascii_general_ci")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_session_extensions", x => x.id);
                    table.ForeignKey(
                        name: "FK_session_extensions_parking_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "parking_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_session_extensions_parking_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "parking_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.InsertData(
                table: "zones",
                columns: new[] { "id", "code", "currency", "is_active", "kind", "name", "time_zone_id" },
                values: new object[,]
                {
                    { new Guid("10000000-0000-0000-0000-000000000001"), "Z1", "RSD", true, "ZONE", "Zone 1 (Red)", "Europe/Belgrade" },
                    { new Guid("10000000-0000-0000-0000-000000000002"), "Z2", "RSD", true, "ZONE", "Zone 2 (Yellow)", "Europe/Belgrade" },
                    { new Guid("10000000-0000-0000-0000-000000000003"), "Z3", "RSD", true, "ZONE", "Zone 3 (Green)", "Europe/Belgrade" },
                    { new Guid("10000000-0000-0000-0000-000000000004"), "HOSP", "RSD", true, "LOCATION", "Hospital car park", "Europe/Belgrade" }
                });

            migrationBuilder.InsertData(
                table: "tariffs",
                columns: new[] { "id", "currency", "days", "price", "time_from", "time_to", "unit_minutes", "zone_id" },
                values: new object[,]
                {
                    { new Guid("20000000-0000-0000-0000-000000000001"), "RSD", 63, 120m, new TimeOnly(7, 0, 0), new TimeOnly(14, 0, 0), 60, new Guid("10000000-0000-0000-0000-000000000001") },
                    { new Guid("20000000-0000-0000-0000-000000000002"), "RSD", 63, 100m, new TimeOnly(14, 0, 0), new TimeOnly(21, 0, 0), 60, new Guid("10000000-0000-0000-0000-000000000001") },
                    { new Guid("20000000-0000-0000-0000-000000000003"), "RSD", 63, 80m, new TimeOnly(7, 0, 0), new TimeOnly(21, 0, 0), 60, new Guid("10000000-0000-0000-0000-000000000002") },
                    { new Guid("20000000-0000-0000-0000-000000000004"), "RSD", 63, 50m, new TimeOnly(7, 0, 0), new TimeOnly(21, 0, 0), 60, new Guid("10000000-0000-0000-0000-000000000003") },
                    { new Guid("20000000-0000-0000-0000-000000000005"), "RSD", 127, 100m, new TimeOnly(7, 0, 0), new TimeOnly(21, 0, 0), 60, new Guid("10000000-0000-0000-0000-000000000004") }
                });

            migrationBuilder.InsertData(
                table: "zone_rules",
                columns: new[] { "zone_id", "billing_days", "billing_end", "billing_start", "extension_allowed", "max_extension_minutes", "max_extensions", "max_minutes", "min_minutes", "step_minutes" },
                values: new object[,]
                {
                    { new Guid("10000000-0000-0000-0000-000000000001"), 63, new TimeOnly(21, 0, 0), new TimeOnly(7, 0, 0), true, 60, 2, 120, 30, 30 },
                    { new Guid("10000000-0000-0000-0000-000000000002"), 63, new TimeOnly(21, 0, 0), new TimeOnly(7, 0, 0), true, 60, 2, 180, 30, 30 },
                    { new Guid("10000000-0000-0000-0000-000000000003"), 63, new TimeOnly(21, 0, 0), new TimeOnly(7, 0, 0), true, 120, 3, 240, 30, 30 },
                    { new Guid("10000000-0000-0000-0000-000000000004"), 127, new TimeOnly(21, 0, 0), new TimeOnly(7, 0, 0), false, 0, 0, 60, 30, 30 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_inbox_events_event_id",
                table: "inbox_events",
                column: "event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parking_orders_idempotency_key",
                table: "parking_orders",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parking_orders_merchant_order_id",
                table: "parking_orders",
                column: "merchant_order_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parking_orders_psp_transaction_id",
                table: "parking_orders",
                column: "psp_transaction_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parking_orders_session_id",
                table: "parking_orders",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_parking_orders_status_expires_at",
                table: "parking_orders",
                columns: new[] { "status", "expires_at" });

            migrationBuilder.CreateIndex(
                name: "IX_parking_sessions_open_vehicle_key",
                table: "parking_sessions",
                column: "open_vehicle_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parking_sessions_status_ends_at",
                table: "parking_sessions",
                columns: new[] { "status", "ends_at" });

            migrationBuilder.CreateIndex(
                name: "IX_parking_sessions_user_id",
                table: "parking_sessions",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_parking_sessions_vehicle_id",
                table: "parking_sessions",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "IX_parking_sessions_zone_id",
                table: "parking_sessions",
                column: "zone_id");

            migrationBuilder.CreateIndex(
                name: "IX_scheduled_notifications_session_id",
                table: "scheduled_notifications",
                column: "session_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_scheduled_notifications_status_notify_at",
                table: "scheduled_notifications",
                columns: new[] { "status", "notify_at" });

            migrationBuilder.CreateIndex(
                name: "IX_scheduled_notifications_user_id",
                table: "scheduled_notifications",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_session_extensions_order_id",
                table: "session_extensions",
                column: "order_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_session_extensions_pending_session_key",
                table: "session_extensions",
                column: "pending_session_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_session_extensions_session_id",
                table: "session_extensions",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_tariffs_zone_id",
                table: "tariffs",
                column: "zone_id");

            migrationBuilder.CreateIndex(
                name: "IX_users_email",
                table: "users",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_user_id_plate",
                table: "vehicles",
                columns: new[] { "user_id", "plate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_zones_code",
                table: "zones",
                column: "code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_log");

            migrationBuilder.DropTable(
                name: "inbox_events");

            migrationBuilder.DropTable(
                name: "notification_settings");

            migrationBuilder.DropTable(
                name: "scheduled_notifications");

            migrationBuilder.DropTable(
                name: "session_extensions");

            migrationBuilder.DropTable(
                name: "tariffs");

            migrationBuilder.DropTable(
                name: "zone_rules");

            migrationBuilder.DropTable(
                name: "parking_orders");

            migrationBuilder.DropTable(
                name: "parking_sessions");

            migrationBuilder.DropTable(
                name: "vehicles");

            migrationBuilder.DropTable(
                name: "zones");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
