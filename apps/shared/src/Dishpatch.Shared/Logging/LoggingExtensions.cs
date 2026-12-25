using Microsoft.Extensions.Logging;

namespace Dishpatch.Shared.Logging;

public static class LoggingExtensions
{
    public static ILoggingBuilder AddJsonLines(this ILoggingBuilder logging, string serviceName) =>
        logging
            .AddConsole(console => console.FormatterName = JsonLineFormatter.FormatterName)
            .AddConsoleFormatter<JsonLineFormatter, JsonLineFormatterOptions>(
                options => options.ServiceName = serviceName);
}
