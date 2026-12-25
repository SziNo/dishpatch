using System.Text.RegularExpressions;

namespace Dishpatch.Testing;

/// <summary>Files of apps/ that the tests share with the local stack.</summary>
public static class Repository
{
    public static string Apps { get; } = FindApps();

    // The programs. The project reference only makes sure that they are built.
    public static string Api { get; } = Program("api", "Dishpatch.Api");

    public static string KitchenWorker { get; } = Program("kitchen-worker", "Dishpatch.KitchenWorker");

    public static string DispatchWorker { get; } = Program("dispatch-worker", "Dishpatch.DispatchWorker");

    public static string PaymentProvider { get; } = Program("payment-provider", "Dishpatch.PaymentProvider");

    /// <summary>The image of a service in compose.yaml: the one place where it is pinned.</summary>
    public static string Image(string name)
    {
        var compose = File.ReadAllText(Path.Combine(Apps, "compose.yaml"));
        var match = Regex.Match(compose, $@"image: ((?:\S+/)?{Regex.Escape(name)}:\S+@sha256:[0-9a-f]{{64}})");
        return match.Success ? match.Groups[1].Value : throw new InvalidOperationException($"compose.yaml pins no {name}");
    }

    /// <summary>In the same configuration (Debug or Release) as these tests.</summary>
    private static string Program(string folder, string name)
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        return Path.Combine(Apps, folder, "src", name, "bin", output.Parent!.Name, output.Name, name + ".dll");
    }

    private static string FindApps()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "compose.yaml")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("compose.yaml was not found above the tests");
        }

        return folder.FullName;
    }
}
