using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Psp.BankIntegration.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentIdIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_bank_requests_payment_id",
                table: "bank_requests",
                column: "payment_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_bank_requests_payment_id",
                table: "bank_requests");
        }
    }
}
