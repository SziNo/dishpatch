using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dishpatch.Data.Migrations
{
    /// <summary>
    /// What each service may do, table by table. The tables belong to the owner, so without a line
    /// here a service cannot even read. A migration that adds a table adds its grants too;
    /// RightsTests holds the whole list.
    /// </summary>
    public partial class Grants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- The menu: the admin area edits it freely.
                GRANT SELECT, INSERT, UPDATE, DELETE
                    ON dishpatch.menu_categories, dishpatch.dishes, dishpatch.opening_hours TO dishpatch_api;
                -- Orders and users point at a restaurant, and nobody deletes a user or an order.
                GRANT SELECT, INSERT, UPDATE
                    ON dishpatch.restaurants, dishpatch.users, dishpatch.orders TO dishpatch_api;
                -- History: written once.
                GRANT SELECT, INSERT ON dishpatch.order_lines, dishpatch.order_events TO dishpatch_api;
                -- The relay marks a message as published, and old ones are cleaned up.
                GRANT SELECT, INSERT, UPDATE, DELETE ON dishpatch.outbox_messages TO dishpatch_api;

                GRANT SELECT, INSERT, DELETE ON kitchen.processed_messages TO dishpatch_kitchen;

                GRANT SELECT, INSERT, DELETE ON dispatch.processed_messages TO dishpatch_dispatch;
                GRANT SELECT ON dispatch.couriers TO dishpatch_dispatch;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                REVOKE ALL ON ALL TABLES IN SCHEMA dishpatch FROM dishpatch_api;
                REVOKE ALL ON ALL TABLES IN SCHEMA kitchen FROM dishpatch_kitchen;
                REVOKE ALL ON ALL TABLES IN SCHEMA dispatch FROM dishpatch_dispatch;
                """);
        }
    }
}
