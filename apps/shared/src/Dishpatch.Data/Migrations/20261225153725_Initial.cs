using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dishpatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "dispatch");

            migrationBuilder.EnsureSchema(
                name: "dishpatch");

            migrationBuilder.EnsureSchema(
                name: "kitchen");

            migrationBuilder.CreateTable(
                name: "couriers",
                schema: "dispatch",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    delivery_seconds = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_couriers", x => x.id);
                    table.CheckConstraint("ck_couriers_delivery_seconds", "delivery_seconds > 0");
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "dishpatch",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    trace_parent = table.Column<string>(type: "character varying(55)", maxLength: 55, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "processed_messages",
                schema: "dispatch",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_processed_messages", x => x.message_id);
                });

            migrationBuilder.CreateTable(
                name: "processed_messages",
                schema: "kitchen",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_processed_messages", x => x.message_id);
                });

            migrationBuilder.CreateTable(
                name: "restaurants",
                schema: "dishpatch",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    cuisine = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    accepting_orders = table.Column<bool>(type: "boolean", nullable: false),
                    delivery_minutes = table.Column<int>(type: "integer", nullable: false),
                    preparation_seconds = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_restaurants", x => x.id);
                    table.CheckConstraint("ck_restaurants_delivery_minutes", "delivery_minutes > 0");
                    table.CheckConstraint("ck_restaurants_preparation_seconds", "preparation_seconds > 0");
                });

            migrationBuilder.CreateTable(
                name: "menu_categories",
                schema: "dishpatch",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    restaurant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_categories", x => x.id);
                    table.ForeignKey(
                        name: "fk_menu_categories_restaurants_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "dishpatch",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "opening_hours",
                schema: "dishpatch",
                columns: table => new
                {
                    restaurant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<int>(type: "integer", nullable: false),
                    opens = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    closes = table.Column<TimeOnly>(type: "time without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_opening_hours", x => new { x.restaurant_id, x.day });
                    table.CheckConstraint("ck_opening_hours_day", "day BETWEEN 0 AND 6");
                    table.ForeignKey(
                        name: "fk_opening_hours_restaurants_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "dishpatch",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "users",
                schema: "dishpatch",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    display_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    restaurant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.id);
                    table.ForeignKey(
                        name: "fk_users_restaurants_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "dishpatch",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dishes",
                schema: "dishpatch",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    price_cents = table.Column<int>(type: "integer", nullable: false),
                    available = table.Column<bool>(type: "boolean", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dishes", x => x.id);
                    table.CheckConstraint("ck_dishes_price", "price_cents > 0");
                    table.ForeignKey(
                        name: "fk_dishes_menu_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "dishpatch",
                        principalTable: "menu_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "orders",
                schema: "dishpatch",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    restaurant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    total_cents = table.Column<int>(type: "integer", nullable: false),
                    delivery_address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_orders", x => x.id);
                    table.CheckConstraint("ck_orders_status", "status IN ('placed', 'payment_failed', 'paid', 'rejected', 'accepted', 'preparing', 'ready', 'picked_up', 'on_the_way', 'delivered')");
                    table.CheckConstraint("ck_orders_total", "total_cents >= 0");
                    table.ForeignKey(
                        name: "fk_orders_restaurants_restaurant_id",
                        column: x => x.restaurant_id,
                        principalSchema: "dishpatch",
                        principalTable: "restaurants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_orders_users_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "dishpatch",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_events",
                schema: "dishpatch",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_events", x => new { x.order_id, x.status });
                    table.CheckConstraint("ck_order_events_status", "status IN ('placed', 'payment_failed', 'paid', 'rejected', 'accepted', 'preparing', 'ready', 'picked_up', 'on_the_way', 'delivered')");
                    table.ForeignKey(
                        name: "fk_order_events_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "dishpatch",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "order_lines",
                schema: "dishpatch",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dish_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dish_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    unit_price_cents = table.Column<int>(type: "integer", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_lines", x => new { x.order_id, x.dish_id });
                    table.CheckConstraint("ck_order_lines_quantity", "quantity BETWEEN 1 AND 99");
                    table.CheckConstraint("ck_order_lines_unit_price", "unit_price_cents >= 0");
                    table.ForeignKey(
                        name: "fk_order_lines_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "dishpatch",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_dishes_category_id",
                schema: "dishpatch",
                table: "dishes",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_menu_categories_restaurant_id",
                schema: "dishpatch",
                table: "menu_categories",
                column: "restaurant_id");

            migrationBuilder.CreateIndex(
                name: "ix_orders_customer_id_created_at",
                schema: "dishpatch",
                table: "orders",
                columns: new[] { "customer_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_restaurant_id_status",
                schema: "dishpatch",
                table: "orders",
                columns: new[] { "restaurant_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_created_at",
                schema: "dishpatch",
                table: "outbox_messages",
                column: "created_at",
                filter: "published_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_users_restaurant_id",
                schema: "dishpatch",
                table: "users",
                column: "restaurant_id");

            migrationBuilder.CreateIndex(
                name: "ix_users_subject",
                schema: "dishpatch",
                table: "users",
                column: "subject",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "couriers",
                schema: "dispatch");

            migrationBuilder.DropTable(
                name: "dishes",
                schema: "dishpatch");

            migrationBuilder.DropTable(
                name: "opening_hours",
                schema: "dishpatch");

            migrationBuilder.DropTable(
                name: "order_events",
                schema: "dishpatch");

            migrationBuilder.DropTable(
                name: "order_lines",
                schema: "dishpatch");

            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "dishpatch");

            migrationBuilder.DropTable(
                name: "processed_messages",
                schema: "dispatch");

            migrationBuilder.DropTable(
                name: "processed_messages",
                schema: "kitchen");

            migrationBuilder.DropTable(
                name: "menu_categories",
                schema: "dishpatch");

            migrationBuilder.DropTable(
                name: "orders",
                schema: "dishpatch");

            migrationBuilder.DropTable(
                name: "users",
                schema: "dishpatch");

            migrationBuilder.DropTable(
                name: "restaurants",
                schema: "dishpatch");
        }
    }
}
