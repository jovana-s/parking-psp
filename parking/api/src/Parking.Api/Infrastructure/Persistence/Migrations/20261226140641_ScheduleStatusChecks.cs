using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScheduleStatusChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Orders that already wait for their payment are checked too, instead of waiting forever.
            migrationBuilder.Sql("UPDATE parking_orders SET next_check_at = expires_at WHERE status = 'PENDING_PAYMENT'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE parking_orders SET next_check_at = NULL");
        }
    }
}
