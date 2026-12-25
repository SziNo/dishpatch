namespace Dishpatch.Shared.Settings;

/// <summary>The settings are wrong. It carries every problem, so one start shows them all.</summary>
public sealed class SettingsException(IReadOnlyList<string> problems)
    : Exception("Invalid settings: " + string.Join("; ", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}
