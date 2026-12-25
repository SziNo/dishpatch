using System.Text.RegularExpressions;

namespace Dishpatch.Api.Tests;

/// <summary>Files of apps/ that the tests share with the local stack.</summary>
internal static class Repository
{
    public static string Apps { get; } = FindApps();

    /// <summary>The image of a service in compose.yaml: the one place where it is pinned.</summary>
    public static string Image(string name)
    {
        var compose = File.ReadAllText(Path.Combine(Apps, "compose.yaml"));
        var match = Regex.Match(compose, $@"image: ((?:\S+/)?{Regex.Escape(name)}:\S+@sha256:[0-9a-f]{{64}})");
        return match.Success ? match.Groups[1].Value : throw new InvalidOperationException($"compose.yaml pins no {name}");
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
