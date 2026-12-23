using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Psp.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAmountHmac : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "amount_hmac",
                table: "transactions",
                type: "varchar(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "")
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "amount_hmac",
                table: "transactions");
        }
    }
}
