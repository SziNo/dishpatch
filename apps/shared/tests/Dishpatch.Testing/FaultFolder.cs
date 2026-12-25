using System.Diagnostics;

namespace Dishpatch.Testing;

/// <summary>
/// A fault file like the one of a ConfigMap: Kubernetes writes each version into a new folder, and then
/// turns a link to it. So the file itself never changes, and a file watcher would miss it.
/// </summary>
public sealed class FaultFolder : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dishpatch-faults-").FullName;
    private int _version;

    public FaultFolder(string json = "{}")
    {
        Write(json);
        File.CreateSymbolicLink(Path.Combine(_root, "faults.json"), Path.Combine("data", "faults.json"));
    }

    public Dictionary<string, string> Settings => new()
    {
        ["DISHPATCH_FAULTS_ENABLED"] = "true",
        ["DISHPATCH_FAULTS_FILE"] = Path.Combine(_root, "faults.json"),
    };

    public void Write(string json)
    {
        var folder = $"v{++_version}";
        Directory.CreateDirectory(Path.Combine(_root, folder));
        File.WriteAllText(Path.Combine(_root, folder, "faults.json"), json);
        var next = Path.Combine(_root, "next");
        Directory.CreateSymbolicLink(next, folder);
        // In one step, as Kubernetes does it. File.Move follows the link, and does not find a file there.
        using var move = Process.Start("mv", ["-T", next, Path.Combine(_root, "data")]);
        move.WaitForExit();
        Assert.Equal(0, move.ExitCode);
    }

    /// <summary>Only this fault, and waits until the service has seen it.</summary>
    public async Task Switch(ServiceProcess service, string fault, string settings = "")
    {
        Write($$"""{ "{{fault}}": { "enabled": true{{settings}} } }""");
        await Eventually.True(async () => await service.Metric("dishpatch_faults_active", $"fault=\"{fault}\"") == 1);
    }

    public async Task Off(ServiceProcess service, string fault)
    {
        Write("{}");
        await Eventually.True(async () => await service.Metric("dishpatch_faults_active", $"fault=\"{fault}\"") == 0);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
