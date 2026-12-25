namespace Dishpatch.Api.Auth;

/// <summary>Who changed what: one log line with ids, never the text that was typed.</summary>
internal sealed partial class AuditLog(ILoggerFactory loggers, CurrentUser current)
{
    private readonly ILogger _logger = loggers.CreateLogger("Dishpatch.Audit");

    /// <param name="action">A fixed name, like "dish.changed".</param>
    public async Task Write(string action, Guid targetId, CancellationToken cancel) =>
        Changed(_logger, action, targetId, (await current.Get(cancel)).Id);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Action} {TargetId} by {AdminUserId}")]
    private static partial void Changed(ILogger logger, string action, Guid targetId, Guid adminUserId);
}
