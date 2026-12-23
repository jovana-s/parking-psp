using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Psp.BankIntegration.Migrations
{
    /// <inheritdoc />
    public partial class InitialBank : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "bank_requests",
                columns: table => new
                {
                    transaction_id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    bank_merchant_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    stan = table.Column<string>(type: "char(6)", fixedLength: true, maxLength: 6, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    psp_timestamp = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    payment_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    payment_url = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bank_requests", x => x.transaction_id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "stan_counter",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false),
                    issued = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stan_counter", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.InsertData(
                table: "stan_counter",
                columns: new[] { "id", "issued" },
                values: new object[] { 1, 0L });

            migrationBuilder.CreateIndex(
                name: "IX_bank_requests_bank_merchant_id_stan_psp_timestamp",
                table: "bank_requests",
                columns: new[] { "bank_merchant_id", "stan", "psp_timestamp" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bank_requests");

            migrationBuilder.DropTable(
                name: "stan_counter");
        }
    }
}
