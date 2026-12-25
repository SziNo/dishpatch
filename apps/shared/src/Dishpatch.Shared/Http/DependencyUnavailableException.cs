namespace Dishpatch.Shared.Http;

/// <summary>
/// Something this service needs does not answer. The client gets a 503 ("try again later") and not
/// a 500 ("we have a bug"), and a dashboard can tell the two apart.
/// </summary>
public sealed class DependencyUnavailableException(string dependency, Exception inner)
    : Exception($"{dependency} is not available", inner);
