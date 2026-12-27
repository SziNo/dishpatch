using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dishpatch.Data.Migrations
{
    /// <summary>
    /// What the sales report may read, column by column: not who ordered, and not where it was delivered.
    /// setup.sql makes the role, so it has to run before this.
    /// </summary>
    public partial class ReportRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                GRANT SELECT (id) ON dishpatch.dishes TO dishpatch_report;
                GRANT SELECT (id, status, created_at) ON dishpatch.orders TO dishpatch_report;
                GRANT SELECT (order_id, dish_id, quantity, unit_price_cents) ON dishpatch.order_lines TO dishpatch_report;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("REVOKE ALL ON dishpatch.dishes, dishpatch.orders, dishpatch.order_lines FROM dishpatch_report;");
        }
    }
}
