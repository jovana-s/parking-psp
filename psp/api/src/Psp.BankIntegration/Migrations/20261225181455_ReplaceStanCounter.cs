using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Psp.BankIntegration.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceStanCounter : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stan_numbers",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stan_numbers", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            // The numbers go on from the last issued one: a row with an explicit ID also moves AUTO_INCREMENT forward.
            migrationBuilder.Sql("INSERT INTO stan_numbers (id) SELECT issued FROM stan_counter WHERE issued > 0;");

            migrationBuilder.DropTable(
                name: "stan_counter");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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

            migrationBuilder.Sql("UPDATE stan_counter SET issued = (SELECT COALESCE(MAX(id), 0) FROM stan_numbers) WHERE id = 1;");

            migrationBuilder.DropTable(
                name: "stan_numbers");
        }
    }
}
