using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Dishpatch.Shared.Tests;

/// <summary>Replaces standard output, so a test sees the bytes the service really writes.</summary>
internal sealed class LogCapture : IDisposable
{
    private readonly TextWriter _original = Console.Out;
    private readonly LineWriter _writer = new();

    public LogCapture() => Console.SetOut(_writer);

    public IReadOnlyCollection<string> Lines => _writer.Lines;

    /// <summary>The console logger writes on its own thread, so wait for the line.</summary>
    public async Task<JsonElement> WaitFor(Func<JsonElement, bool> matches)
    {
        var start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5))
        {
            foreach (var line in Lines)
            {
                var json = JsonDocument.Parse(line).RootElement;
                if (matches(json))
                {
                    return json;
                }
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("No such log line in:\n" + string.Join('\n', Lines));
    }

    public Task<JsonElement> WaitForRequest() =>
        WaitFor(line => line.GetProperty("logger").GetString() == "Dishpatch.RequestLog");

    public void Dispose() => Console.SetOut(_original);

    private sealed class LineWriter : TextWriter
    {
        private readonly StringBuilder _line = new();
        private readonly ConcurrentQueue<string> _lines = new();

        public override Encoding Encoding => Encoding.UTF8;

        public IReadOnlyCollection<string> Lines => _lines.ToArray();

        public override void Write(char value)
        {
            lock (_line)
            {
                if (value != '\n')
                {
                    _line.Append(value);
                    return;
                }

                _lines.Enqueue(_line.ToString());
                _line.Clear();
            }
        }
    }
}
