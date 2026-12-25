using Dishpatch.Shared.Settings;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Shared.Logging;

/// <summary>Reports wrong settings in the same JSON form as every other line, before a host exists.</summary>
public static partial class StartupFailure
{
    /// <returns>The exit code of the process.</returns>
    public static int Report(string serviceName, SettingsException exception)
    {
        // Disposing the factory writes out the queued lines.
        using var factory = LoggerFactory.Create(logging => logging.AddJsonLines(serviceName));
        var logger = factory.CreateLogger("Dishpatch.Startup");
        foreach (var problem in exception.Problems)
        {
            InvalidSetting(logger, problem);
        }

        return 1;
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "Invalid settings: {Problem}")]
    private static partial void InvalidSetting(ILogger logger, string problem);
}
