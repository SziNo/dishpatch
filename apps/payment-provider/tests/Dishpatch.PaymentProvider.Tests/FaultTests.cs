using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;

namespace Dishpatch.PaymentProvider.Tests;

/// <summary>The real program, with a fault file that changes while it runs.</summary>
public sealed class FaultTests : IDisposable
{
    private readonly FaultFolder _faults = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _faults.Dispose();

    [Fact]
    public async Task Faults_come_and_go_with_the_file()
    {
        await using var service = await Serve(_faults.Settings);
        Assert.Equal(HttpStatusCode.Created, await Pay(service));

        await _faults.Switch(service, "payment.errors");
        Assert.Equal(HttpStatusCode.InternalServerError, await Pay(service));

        // A mistake in the file changes nothing, and is told once.
        _faults.Write("""{ "payment.eror": { "enabled": true } }""");
        await Eventually.True(() => service.Output.Contains("was not taken", StringComparison.Ordinal));
        await Task.Delay(2500, Cancel);
        Assert.Single(service.Output.Split('\n'), line => line.Contains("was not taken", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.InternalServerError, await Pay(service));

        await _faults.Switch(service, "payment.latency", """, "delayMs": 700""");
        var start = Stopwatch.GetTimestamp();
        Assert.Equal(HttpStatusCode.Created, await Pay(service));
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0.65, 5);

        await _faults.Switch(service, "payment.down");
        await Assert.ThrowsAsync<HttpRequestException>(() => Pay(service));

        await _faults.Off(service, "payment.down");
        Assert.Equal(HttpStatusCode.Created, await Pay(service));
        Assert.Contains("Fault payment.latency is on (share 1, delayMs 700)", service.Output, StringComparison.Ordinal);
        Assert.Contains("Fault payment.latency is off", service.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_share_hits_only_a_part_of_the_calls()
    {
        _faults.Write("""{ "payment.errors": { "enabled": true, "share": 0.5 } }""");
        await using var service = await Serve(_faults.Settings);

        var answers = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Pay(service)));

        Assert.InRange(answers.Count(status => status == HttpStatusCode.InternalServerError), 60, 140);
    }

    [Fact]
    public async Task Without_the_master_switch_the_file_means_nothing()
    {
        _faults.Write("""{ "payment.errors": { "enabled": true } }""");
        var settings = _faults.Settings;
        settings.Remove("DISHPATCH_FAULTS_ENABLED");
        await using var service = await Serve(settings);

        Assert.Equal(HttpStatusCode.Created, await Pay(service));
        Assert.DoesNotContain("dishpatch_faults", await service.Management.GetStringAsync("/metrics", Cancel), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_wrong_file_stops_the_start()
    {
        _faults.Write("""{ "payment.eror": { "enabled": true } }""");

        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => Serve(_faults.Settings));

        Assert.Contains("DISHPATCH_FAULTS_FILE is wrong", problem.Message, StringComparison.Ordinal);
    }

    private static Task<ServiceProcess> Serve(Dictionary<string, string> settings)
    {
        settings["DISHPATCH_PAYMENT_LATENCY_MS"] = "0";
        return ServiceProcess.Serve(Repository.PaymentProvider, settings, Cancel);
    }

    private static async Task<HttpStatusCode> Pay(ServiceProcess service)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/authorizations")
        {
            Content = JsonContent.Create(new { amountCents = 1250, card = "valid" }),
        };
        request.Headers.Add("Idempotency-Key", $"{Guid.NewGuid()}");
        using var response = await service.Http.SendAsync(request, Cancel);
        return response.StatusCode;
    }
}
