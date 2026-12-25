using Dishpatch.Shared.Settings;

namespace Dishpatch.Messaging;

/// <summary>The kitchens and the couriers are simulated. 10 makes them ten times faster, for tests and load.</summary>
public sealed record SimulationSpeed(int Factor)
{
    public static SimulationSpeed Read(SettingsReader reader) =>
        new(reader.WholeNumber("DISHPATCH_SIMULATION_SPEED", 1, 1, 1000));

    /// <summary>A time around this one: 20 % shorter or longer at most.</summary>
    public TimeSpan Around(double seconds)
    {
#pragma warning disable CA5394 // A simulation, not a secret.
        return TimeSpan.FromSeconds(seconds * (0.8 + (Random.Shared.NextDouble() * 0.4)) / Factor);
#pragma warning restore CA5394
    }
}
