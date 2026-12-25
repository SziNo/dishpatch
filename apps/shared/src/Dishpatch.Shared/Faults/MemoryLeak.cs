using Microsoft.Extensions.Hosting;

namespace Dishpatch.Shared.Faults;

/// <summary>The fault memory.leak: holds more and more memory, until the container's limit ends the process.</summary>
internal sealed class MemoryLeak(FaultSwitch faults) : BackgroundService
{
    private const int Megabyte = 1024 * 1024;

    private readonly List<byte[]> _held = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (faults.Enabled && !stoppingToken.IsCancellationRequested)
        {
            var fault = faults.Active(FaultCatalog.MemoryLeak);
            if (fault is null)
            {
                _held.Clear();
            }
            else
            {
                var block = GC.AllocateUninitializedArray<byte>(Megabyte);
                Array.Fill(block, (byte)1); // memory that nobody has written to is not really used
                _held.Add(block);
            }

            await Task.Delay(TimeSpan.FromMinutes(1) / (fault?.PerMinute ?? 60), stoppingToken)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
