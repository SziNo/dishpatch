using Npgsql;

namespace Dishpatch.Api.Tests;

/// <summary>db/setup.sql, run by an administrator with only CREATEROLE, as on RDS.</summary>
public sealed class SetupSqlTests
{
    private static readonly string[] s_roles = ["dishpatch_owner", "dishpatch_api", "dishpatch_kitchen", "dishpatch_dispatch", "dishpatch_report"];

    private const string RolesAndSchemas =
        """
        SELECT concat_ws(' ', rolname, rolcanlogin, rolsuper, rolcreaterole, rolcreatedb, rolreplication, rolbypassrls)
        FROM pg_roles WHERE rolname LIKE 'dishpatch%'
        UNION ALL
        SELECT concat_ws(' ', nspname, nspowner::regrole, nspacl) FROM pg_namespace
        WHERE nspname IN ('public', 'dishpatch', 'kitchen', 'dispatch')
        UNION ALL
        SELECT concat_ws(' ', roleid::regrole, member::regrole, admin_option, inherit_option, set_option)
        FROM pg_auth_members WHERE member = 'dishpatch_admin'::regrole
        ORDER BY 1
        """;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_runs_twice_changes_passwords_and_keeps_the_data()
    {
        await using var database = await TestDatabase.Start(Cancel);
        Assert.Equal(["f t f"], await AsAdmin(
            database, "SELECT concat_ws(' ', rolsuper, rolcreaterole, rolcreatedb) FROM pg_roles WHERE rolname = current_user"));

        // The first run, and the same again: nothing changes.
        await AssertRuns(database, "first");
        var afterFirst = await AsAdmin(database, RolesAndSchemas);
        await AssertRuns(database, "first");
        Assert.Equal(afterFirst, await AsAdmin(database, RolesAndSchemas));
        Assert.All(s_roles, role => Assert.Contains($"{role} t f f f f f", afterFirst));

        // Something to lose.
        var settings = database.Settings("DISHPATCH_DB_OWNER_PASSWORD", "dishpatch_owner");
        Assert.Equal(0, (await ServiceProcess.Run(Repository.Api, "migrate", settings, Cancel)).ExitCode);
        Assert.Equal(0, (await ServiceProcess.Run(Repository.Api, "seed-demo", settings, Cancel)).ExitCode);

        // The password change, twice in a row too.
        await AssertRuns(database, "second");
        await AssertRuns(database, "second");
        Assert.Equal(afterFirst, await AsAdmin(database, RolesAndSchemas));
        foreach (var role in s_roles)
        {
            Assert.Equal([role], await database.Query(role, "SELECT current_user", Cancel, TestDatabase.Password(role, "second")));
            var refused = await Assert.ThrowsAsync<PostgresException>(() => database.Connect(role, Cancel));
            Assert.Equal(PostgresErrorCodes.InvalidPassword, refused.SqlState);
        }

        Assert.Equal(["12"], await database.Query(
            "dishpatch_api", "SELECT count(*) FROM dishpatch.restaurants", Cancel, TestDatabase.Password("dishpatch_api", "second")));
    }

    [Fact]
    public async Task A_missing_password_stops_it_before_it_changes_anything()
    {
        await using var database = await TestDatabase.Start(Cancel);

        foreach (var variable in new[] { "OWNER", "API", "KITCHEN", "DISPATCH", "REPORT" })
        {
            var result = await database.RunSetup(Cancel, leaveOut: $"DISHPATCH_DB_{variable}_PASSWORD");
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("set all five", result.Stderr, StringComparison.Ordinal);
        }

        Assert.Equal(["0"], await AsAdmin(
            database, "SELECT count(*) FROM pg_roles WHERE rolname LIKE 'dishpatch%' AND rolname <> 'dishpatch_admin'"));
    }

    private static async Task AssertRuns(TestDatabase database, string generation)
    {
        var result = await database.RunSetup(Cancel, generation);
        Assert.True(result.ExitCode == 0, result.Stderr);
        Assert.DoesNotContain("WARNING", result.Stderr, StringComparison.Ordinal);
    }

    private static Task<List<string>> AsAdmin(TestDatabase database, string sql) =>
        database.Query(TestDatabase.Admin, sql, Cancel, "admin-local-only");
}
