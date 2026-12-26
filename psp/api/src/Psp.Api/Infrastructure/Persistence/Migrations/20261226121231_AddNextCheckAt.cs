using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Psp.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNextCheckAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "next_check_at",
                table: "transactions",
                type: "datetime(6)",
                nullable: true);

            // Transactions that already wait for an outcome are checked too, instead of waiting forever.
            migrationBuilder.Sql("UPDATE transactions SET next_check_at = expires_at WHERE status IN ('INITIATED', 'AWAITING_PAYMENT')");

            migrationBuilder.CreateIndex(
                name: "IX_transactions_next_check_at",
                table: "transactions",
                column: "next_check_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_transactions_next_check_at",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "next_check_at",
                table: "transactions");
        }
    }
}
