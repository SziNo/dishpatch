using Microsoft.Extensions.Configuration;

namespace Dishpatch.Shared.Tests;

public class ChangeEventTests
{
    [Fact]
    public async Task A_start_is_a_log_line_and_a_metric_with_the_same_hash()
    {
        using var logs = new LogCapture();
        await using var service = await TestService.Start();

        var line = await logs.WaitFor(line => line.GetProperty("logger").GetString() == "Dishpatch.Shared.ChangeEvent");

        var hash = line.GetProperty("configuration").GetString()!;
        Assert.Matches("^[0-9a-f]{12}$", hash);
        var metrics = await service.Management.GetStringAsync("/metrics", TestContext.Current.CancellationToken);
        // More than one here: the other tests' services are in this process too.
        Assert.Contains(metrics.Split('\n'), sample => sample.StartsWith("dishpatch_build_info{", StringComparison.Ordinal)
            && sample.Contains($"configuration=\"{hash}\"", StringComparison.Ordinal));
    }

    [Fact]
    public void The_hash_changes_with_a_setting_but_not_with_a_fault_or_a_secret()
    {
        var hash = Hash(("DISHPATCH_DB_HOST", "postgres"));

        Assert.NotEqual(hash, Hash(("DISHPATCH_DB_HOST", "postgers")));
        Assert.Equal(hash, Hash(
            ("DISHPATCH_DB_HOST", "postgres"), ("DISHPATCH_CACHE_MENU_SECONDS", ""), ("PATH", "/bin"),
            ("DISHPATCH_FAULTS_ENABLED", "true"), ("DISHPATCH_DB_API_PASSWORD", "secret"), ("OTEL_EXPORTER_OTLP_HEADERS", "token")));

        static string Hash(params (string Name, string Value)[] settings) => ChangeEvent.Hash(
            new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(setting => setting.Name, setting => (string?)setting.Value)).Build());
    }
}
