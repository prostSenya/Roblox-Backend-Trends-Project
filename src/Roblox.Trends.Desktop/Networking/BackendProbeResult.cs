namespace Roblox.Trends.Desktop.Networking;

internal enum BackendProbeState
{
    Ready,
    NotReady,
    AuthenticationRequired,
    MissingEndpoint,
    Offline,
    TimedOut,
    UnexpectedResponse
}

// A health probe is not a capabilities handshake, a worker status, or authorization.
internal sealed record BackendProbeResult(
    BackendProbeState State,
    DateTimeOffset CheckedAtUtc,
    int? HttpStatus,
    string Description,
    string? CorrelationId = null);

internal interface IBackendProbe
{
    Task<BackendProbeResult> CheckAsync(CancellationToken cancellationToken);
}
