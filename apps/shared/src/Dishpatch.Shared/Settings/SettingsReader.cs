using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;

namespace Dishpatch.Shared.Settings;

/// <summary>
/// Reads settings by their environment variable's name and collects the problems instead of
/// stopping at the first one. An empty value counts as "not set". A problem names the variable but
/// never repeats its value: the same reader will read passwords.
/// </summary>
public sealed class SettingsReader(IConfiguration configuration)
{
    private readonly List<string> _problems = [];

    public string Required(string name)
    {
        var text = Text(name);
        if (text is null)
        {
            _problems.Add($"{name} is not set");
        }

        return text ?? "";
    }

    /// <summary>A file that must exist when it is named.</summary>
    public string? OptionalFile(string name)
    {
        var path = Text(name);
        if (path is not null && !File.Exists(path))
        {
            _problems.Add($"{name} names a file that does not exist or cannot be read");
        }

        return path;
    }

    public int WholeNumber(string name, int fallback, int min, int max)
    {
        var text = Text(name);
        if (text is null)
        {
            return fallback;
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            && value >= min && value <= max)
        {
            return value;
        }

        _problems.Add($"{name} must be a whole number from {min} to {max}");
        return fallback;
    }

    /// <summary>A switch that is off unless it says "true".</summary>
    public bool Flag(string name)
    {
        var text = Text(name);
        if (text is null || string.Equals(text, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        Require(string.Equals(text, "true", StringComparison.OrdinalIgnoreCase), $"{name} must be true or false");
        return true;
    }

    public T Choice<T>(string name, T fallback)
        where T : struct, Enum
    {
        var text = Text(name);
        if (text is null)
        {
            return fallback;
        }

        // Enum.TryParse would also take a number, so compare the names.
        foreach (var value in Enum.GetValues<T>())
        {
            if (string.Equals(value.ToString(), text, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        _problems.Add($"{name} must be one of {string.Join(", ", Enum.GetNames<T>())}");
        return fallback;
    }

    /// <summary>A comma-separated list of networks in CIDR form.</summary>
    public IReadOnlyList<IPNetwork> Networks(string name, string fallback)
    {
        var networks = new List<IPNetwork>();
        foreach (var part in (Text(name) ?? fallback).Split(',', StringSplitOptions.TrimEntries))
        {
            if (IPNetwork.TryParse(part, out var network))
            {
                networks.Add(network);
            }
            else
            {
                _problems.Add($"{name} must be a comma-separated list of networks, like 10.0.0.0/8");
                break;
            }
        }

        return networks;
    }

    public string? Optional(string name) => Text(name);

    public string WithDefault(string name, string fallback) => Text(name) ?? fallback;

    /// <summary>An IANA name, like "Europe/Budapest".</summary>
    public TimeZoneInfo TimeZone(string name, string fallback)
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById(Text(name) ?? fallback, out var zone))
        {
            return zone;
        }

        _problems.Add($"{name} must be a time zone this system knows, like Europe/Budapest");
        return TimeZoneInfo.Utc;
    }

    public Uri? OptionalHttpUrl(string name)
    {
        var text = Text(name);
        if (text is null)
        {
            return null;
        }

        if (Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
        {
            return url;
        }

        _problems.Add($"{name} must be an absolute http or https URL");
        return null;
    }

    /// <summary>A rule about more than one setting.</summary>
    public void Require(bool condition, string problem)
    {
        if (!condition)
        {
            _problems.Add(problem);
        }
    }

    public void ThrowIfInvalid()
    {
        if (_problems.Count > 0)
        {
            throw new SettingsException(_problems);
        }
    }

    private string? Text(string name)
    {
        var text = configuration[name];
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
