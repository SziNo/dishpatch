using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dishpatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class CartAndPayment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "checkout_id",
                schema: "dishpatch",
                table: "orders",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "payment_failure",
                schema: "dishpatch",
                table: "orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_id",
                schema: "dishpatch",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "cart_items",
                schema: "dishpatch",
                columns: table => new
                {
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dish_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cart_items", x => new { x.customer_id, x.dish_id });
                    table.CheckConstraint("ck_cart_items_quantity", "quantity BETWEEN 1 AND 99");
                    table.ForeignKey(
                        name: "fk_cart_items_dishes_dish_id",
                        column: x => x.dish_id,
                        principalSchema: "dishpatch",
                        principalTable: "dishes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_cart_items_users_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "dishpatch",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_orders_customer_id_checkout_id",
                schema: "dishpatch",
                table: "orders",
                columns: new[] { "customer_id", "checkout_id" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_payment_failure",
                schema: "dishpatch",
                table: "orders",
                sql: "payment_failure IN ('declined', 'insufficient_funds', 'timeout', 'unavailable')");

            migrationBuilder.CreateIndex(
                name: "ix_cart_items_dish_id",
                schema: "dishpatch",
                table: "cart_items",
                column: "dish_id");

            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON dishpatch.cart_items TO dishpatch_api;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cart_items",
                schema: "dishpatch");

            migrationBuilder.DropIndex(
                name: "ix_orders_customer_id_checkout_id",
                schema: "dishpatch",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_orders_payment_failure",
                schema: "dishpatch",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "checkout_id",
                schema: "dishpatch",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "payment_failure",
                schema: "dishpatch",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "payment_id",
                schema: "dishpatch",
                table: "orders");
        }
    }
}
