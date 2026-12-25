[assembly: AssemblyFixture(typeof(Dishpatch.Api.Tests.DemoDatabase))]

namespace Dishpatch.Api.Tests;

/// <summary>One database for the whole test run: set up, migrated and seeded with the real commands.</summary>
public sealed class DemoDatabase : IAsyncLifetime
{
    public TestDatabase Database { get; private set; } = null!;

    public Dictionary<string, string> OwnerSettings => Database.Settings("DISHPATCH_DB_OWNER_PASSWORD", "dishpatch_owner");

    public async ValueTask InitializeAsync()
    {
        var cancel = TestContext.Current.CancellationToken;
        Database = await TestDatabase.Start(cancel);
        var setup = await Database.RunSetup(cancel);
        Assert.True(setup.ExitCode == 0, setup.Stderr);
        foreach (var command in new[] { "migrate", "seed-demo" })
        {
            var (exitCode, output) = await ApiProcess.Run(command, OwnerSettings, cancel);
            Assert.True(exitCode == 0, output);
        }
    }

    public ValueTask DisposeAsync() => Database.DisposeAsync();
}
