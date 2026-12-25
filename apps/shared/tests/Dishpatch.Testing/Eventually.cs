using System.Diagnostics;

namespace Dishpatch.Testing;

public static class Eventually
{
    /// <summary>
    /// Asks again and again until the answer is yes, and fails after the time given. The times are
    /// long on purpose: CI is slow when all the test projects run at once, and only a failure waits.
    /// </summary>
    public static async Task True(Func<Task<bool>> condition, int seconds = 30, Func<string>? orElse = null)
    {
        var start = Stopwatch.GetTimestamp();
        while (!await condition())
        {
            if (Stopwatch.GetElapsedTime(start).TotalSeconds > seconds)
            {
                Assert.Fail($"It did not happen in {seconds} seconds. {orElse?.Invoke()}");
            }

            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }

    public static Task True(Func<bool> condition, int seconds = 30, Func<string>? orElse = null) =>
        True(() => Task.FromResult(condition()), seconds, orElse);
}
