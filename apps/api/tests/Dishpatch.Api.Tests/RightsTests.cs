using Npgsql;

namespace Dishpatch.Api.Tests;

/// <summary>What each role may do. The list is complete: a right that is not here is one too many.</summary>
public sealed class RightsTests(DemoDatabase demo)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_services_have_exactly_these_rights()
    {
        var rights = await demo.Database.Query(
            "dishpatch_owner",
            """
            SELECT concat_ws(' ', role, schemaname || '.' || tablename, string_agg(right_name, ',' ORDER BY right_name))
            FROM pg_tables,
                 unnest(ARRAY['dishpatch_api', 'dishpatch_kitchen', 'dishpatch_dispatch', 'dishpatch_report']) AS role,
                 unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN']) AS right_name
            WHERE schemaname IN ('public', 'dishpatch', 'kitchen', 'dispatch')
              AND has_table_privilege(role, format('%I.%I', schemaname, tablename), right_name)
            GROUP BY role, schemaname, tablename
            ORDER BY 1
            """,
            Cancel);

        Assert.Equal(
            """
            dishpatch_api dishpatch.cart_items DELETE,INSERT,SELECT,UPDATE
            dishpatch_api dishpatch.dishes DELETE,INSERT,SELECT,UPDATE
            dishpatch_api dishpatch.menu_categories DELETE,INSERT,SELECT,UPDATE
            dishpatch_api dishpatch.opening_hours DELETE,INSERT,SELECT,UPDATE
            dishpatch_api dishpatch.order_events INSERT,SELECT
            dishpatch_api dishpatch.order_lines INSERT,SELECT
            dishpatch_api dishpatch.orders INSERT,SELECT,UPDATE
            dishpatch_api dishpatch.outbox_messages DELETE,INSERT,SELECT,UPDATE
            dishpatch_api dishpatch.payment_settlements INSERT,SELECT,UPDATE
            dishpatch_api dishpatch.restaurants INSERT,SELECT,UPDATE
            dishpatch_api dishpatch.users INSERT,SELECT,UPDATE
            dishpatch_dispatch dispatch.couriers SELECT
            dishpatch_dispatch dispatch.deliveries INSERT,SELECT,UPDATE
            dishpatch_dispatch dispatch.outbox_messages DELETE,INSERT,SELECT,UPDATE
            dishpatch_kitchen kitchen.outbox_messages DELETE,INSERT,SELECT,UPDATE
            dishpatch_kitchen kitchen.tickets INSERT,SELECT,UPDATE
            """.ReplaceLineEndings("\n"),
            string.Join('\n', rights));
    }

    [Fact]
    public async Task The_report_reads_only_the_columns_that_it_counts_with()
    {
        var rights = await demo.Database.Query(
            "dishpatch_owner",
            """
            SELECT concat_ws(' ', right_name, table_schema || '.' || table_name, string_agg(column_name, ',' ORDER BY column_name))
            FROM information_schema.columns, unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'REFERENCES']) AS right_name
            WHERE table_schema IN ('public', 'dishpatch', 'kitchen', 'dispatch')
              AND has_column_privilege('dishpatch_report', format('%I.%I', table_schema, table_name), column_name, right_name)
            GROUP BY right_name, table_schema, table_name
            ORDER BY 1
            """,
            Cancel);

        Assert.Equal(
            """
            SELECT dishpatch.dishes id
            SELECT dishpatch.order_lines dish_id,order_id,quantity,unit_price_cents
            SELECT dishpatch.orders created_at,id,status
            """.ReplaceLineEndings("\n"),
            string.Join('\n', rights));
    }

    [Theory]
    [InlineData("dishpatch_api", "DELETE FROM dishpatch.orders")]
    [InlineData("dishpatch_api", "SELECT * FROM kitchen.tickets")]
    [InlineData("dishpatch_api", "SELECT * FROM dishpatch.migrations_history")]
    [InlineData("dishpatch_api", "CREATE TABLE dishpatch.mine (id int)")]
    [InlineData("dishpatch_api", "CREATE TABLE public.mine (id int)")]
    [InlineData("dishpatch_api", "CREATE TEMPORARY TABLE mine (id int)")]
    [InlineData("dishpatch_api", "SET ROLE dishpatch_owner")]
    [InlineData("dishpatch_kitchen", "SELECT * FROM dishpatch.orders")]
    [InlineData("dishpatch_kitchen", "UPDATE dishpatch.orders SET status = 'delivered'")]
    [InlineData("dishpatch_kitchen", "SELECT * FROM dispatch.outbox_messages")]
    [InlineData("dishpatch_dispatch", "SELECT * FROM dishpatch.users")]
    [InlineData("dishpatch_dispatch", "UPDATE dispatch.couriers SET name = 'x'")]
    [InlineData("dishpatch_report", "SELECT delivery_address FROM dishpatch.orders")]
    [InlineData("dishpatch_report", "UPDATE dishpatch.orders SET status = 'delivered'")]
    [InlineData("dishpatch_report", "SELECT * FROM kitchen.tickets")]
    public async Task A_service_cannot_reach_what_is_not_its_own(string role, string sql)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => demo.Database.Query(role, sql, Cancel));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }
}
