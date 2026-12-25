using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace Dishpatch.Shared.Logging;

public sealed class JsonLineFormatterOptions : ConsoleFormatterOptions
{
    public string ServiceName { get; set; } = "";
}

/// <summary>
/// One JSON object per line. The built-in JSON formatter nests the fields under "State" and the
/// trace id under "Scopes"; here every field is at the top, so a query can name it directly.
/// Scopes are left out on purpose: ASP.NET Core puts the raw request path into them.
/// </summary>
public sealed class JsonLineFormatter(IOptionsMonitor<JsonLineFormatterOptions> options)
    : ConsoleFormatter(FormatterName)
{
    public const string FormatterName = "dishpatch-json";

    private static readonly HashSet<string> s_reserved =
        ["timestamp", "level", "logger", "service", "message", "trace_id", "span_id", "exception"];

    public override void Write<TState>(
        in LogEntry<TState> logEntry, IExternalScopeProvider? scopeProvider, TextWriter textWriter)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("timestamp", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
            json.WriteString("level", LevelName(logEntry.LogLevel));
            json.WriteString("logger", logEntry.Category);
            json.WriteString("service", options.CurrentValue.ServiceName);
            json.WriteString("message", logEntry.Formatter(logEntry.State, logEntry.Exception));

            // The console logger formats on the thread that logs, so this is the caller's span.
            if (Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity)
            {
                json.WriteString("trace_id", activity.TraceId.ToHexString());
                json.WriteString("span_id", activity.SpanId.ToHexString());
            }

            if (logEntry.State is IReadOnlyList<KeyValuePair<string, object?>> fields)
            {
                WriteFields(json, fields);
            }

            if (logEntry.Exception is { } exception)
            {
                json.WriteString("exception", exception.ToString());
            }

            json.WriteEndObject();
        }

        textWriter.Write(Encoding.UTF8.GetString(buffer.WrittenSpan));
        textWriter.Write('\n');
    }

    private static void WriteFields(Utf8JsonWriter json, IReadOnlyList<KeyValuePair<string, object?>> fields)
    {
        foreach (var (key, value) in fields)
        {
            if (key.Length == 0 || key == "{OriginalFormat}")
            {
                continue;
            }

            // Message templates use PascalCase ({DurationMs}), the log uses camelCase (durationMs).
            var name = char.ToLowerInvariant(key[0]) + key[1..];
            json.WritePropertyName(s_reserved.Contains(name) ? "field_" + name : name);
            switch (value)
            {
                case null: json.WriteNullValue(); break;
                case bool flag: json.WriteBooleanValue(flag); break;
                case int number: json.WriteNumberValue(number); break;
                case long number: json.WriteNumberValue(number); break;
                case double number when double.IsFinite(number): json.WriteNumberValue(number); break;
                case decimal number: json.WriteNumberValue(number); break;
                default: json.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture)); break;
            }
        }
    }

    private static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Trace => "trace",
        LogLevel.Debug => "debug",
        LogLevel.Information => "info",
        LogLevel.Warning => "warn",
        LogLevel.Error => "error",
        _ => "fatal",
    };
}
