using Dishpatch.Shared.Faults;

namespace Dishpatch.Shared.Tests;

public sealed class FaultFileTests
{
    [Fact]
    public void A_service_takes_its_own_faults_that_are_on()
    {
        const string File = """
            {
              // One file for all the services.
              "payment.latency": { "enabled": true, "share": 0.5 },
              "payment.errors": { "enabled": false, "share": 0.2 },
              "kitchen.slow": { "enabled": true },
              "memory.leak": { "enabled": true, "service": "dishpatch-kitchen-worker" }
            }
            """;

        var payment = Assert.Single(FaultFile.Parse(File, "dishpatch-payment-provider"));

        Assert.Equal("payment.latency", payment.Key);
        Assert.Equal((0.5, 8000), (payment.Value.Share, payment.Value.DelayMs)); // the second one is the default
        Assert.Equal(["kitchen.slow", "memory.leak"], FaultFile.Parse(File, "dishpatch-kitchen-worker").Keys.Order());
        Assert.Empty(FaultFile.Parse(File, "dishpatch-api"));
        Assert.Empty(FaultFile.Parse("{}", "dishpatch-api"));
    }

    [Theory]
    [InlineData("", "JSON")]
    [InlineData("""{ "payment.latncy": { "enabled": true } }""", "payment.latncy")]
    [InlineData("""{ "payment.latency": { "enabled": true, "shares": 0.5 } }""", "JSON")]
    [InlineData("""{ "payment.latency": { "enabled": "true" } }""", "JSON")]
    [InlineData("""{ "payment.latency": { "enabled": true, "share": 50 } }""", "share")]
    [InlineData("""{ "payment.latency": { "enabled": true, "delayMs": 0 } }""", "delayMs")]
    [InlineData("""{ "payment.down": { "enabled": true, "share": 0.5 } }""", "no setting share")]
    [InlineData("""{ "memory.leak": { "enabled": true, "service": "dishpatch" } }""", "that service")]
    [InlineData("""{ "consumer.ignores-readiness": { "enabled": true, "service": "dishpatch-payment-provider" } }""", "that service")]
    [InlineData("""{ "kitchen.poison": { "enabled": true } }""", "dishId")]
    [InlineData("""{ "db.pool-leak": { "enabled": false, "perMinute": -1 } }""", "perMinute")] // also while it is off
    public void A_wrong_file_is_refused_with_the_reason(string file, string reason)
    {
        var problem = Assert.Throws<FormatException>(() => FaultFile.Parse(file, "dishpatch-api"));

        Assert.Contains(reason, problem.Message, StringComparison.Ordinal);
    }
}
