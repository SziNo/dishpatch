using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dishpatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class DispatchAndBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_tickets_status",
                schema: "kitchen",
                table: "tickets");

            migrationBuilder.AddColumn<bool>(
                name: "staffed",
                schema: "kitchen",
                table: "tickets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "board_seen_at",
                schema: "dishpatch",
                table: "restaurants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "deliveries",
                schema: "dispatch",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    courier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_seconds = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    next_step_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    trace_parent = table.Column<string>(type: "character varying(55)", maxLength: 55, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deliveries", x => x.order_id);
                    table.CheckConstraint("ck_deliveries_status", "status IN ('assigned', 'picked_up', 'on_the_way', 'delivered')");
                    table.ForeignKey(
                        name: "fk_deliveries_couriers_courier_id",
                        column: x => x.courier_id,
                        principalSchema: "dispatch",
                        principalTable: "couriers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_settlements",
                schema: "dishpatch",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    next_try_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    trace_parent = table.Column<string>(type: "character varying(55)", maxLength: 55, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_settlements", x => x.order_id);
                    table.CheckConstraint("ck_payment_settlements_action", "action IN ('capture', 'refund')");
                    table.ForeignKey(
                        name: "fk_payment_settlements_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "dishpatch",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_tickets_status",
                schema: "kitchen",
                table: "tickets",
                sql: "status IN ('waiting', 'rejected', 'accepted', 'preparing', 'ready')");

            migrationBuilder.CreateIndex(
                name: "ix_orders_created_at",
                schema: "dishpatch",
                table: "orders",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_orders_placed",
                schema: "dishpatch",
                table: "orders",
                column: "created_at",
                filter: "status = 'placed'");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_courier_id",
                schema: "dispatch",
                table: "deliveries",
                column: "courier_id");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_next_step_at",
                schema: "dispatch",
                table: "deliveries",
                column: "next_step_at",
                filter: "next_step_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_payment_settlements_next_try_at",
                schema: "dishpatch",
                table: "payment_settlements",
                column: "next_try_at",
                filter: "next_try_at IS NOT NULL");

            migrationBuilder.Sql(
                """
                GRANT SELECT, INSERT, UPDATE ON dispatch.deliveries TO dishpatch_dispatch;
                GRANT SELECT, INSERT, UPDATE ON dishpatch.payment_settlements TO dishpatch_api;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "deliveries",
                schema: "dispatch");

            migrationBuilder.DropTable(
                name: "payment_settlements",
                schema: "dishpatch");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tickets_status",
                schema: "kitchen",
                table: "tickets");

            migrationBuilder.DropIndex(
                name: "ix_orders_created_at",
                schema: "dishpatch",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "ix_orders_placed",
                schema: "dishpatch",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "staffed",
                schema: "kitchen",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "board_seen_at",
                schema: "dishpatch",
                table: "restaurants");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tickets_status",
                schema: "kitchen",
                table: "tickets",
                sql: "status IN ('waiting', 'accepted', 'preparing', 'ready')");
        }
    }
}
