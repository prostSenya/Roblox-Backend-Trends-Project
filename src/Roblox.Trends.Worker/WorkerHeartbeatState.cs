namespace Roblox.Trends.Worker;

/// <summary>In-process, lock-protected evidence. A successful idle loop is a cycle,
/// not a successful collection or observation.</summary>
public sealed class WorkerHeartbeatState(TimeProvider clock)
{
    private readonly object _gate = new();
    private DateTime? _cycleUtc;
    private DateTime? _workUtc;
    private string? _errorCode;

    // Supervisor-launched children receive an incarnation chosen before Process.Start.
    // An ordinary standalone worker still allocates its own fresh identity.
    public Guid InstanceId { get; } = ReadInstanceId();

    private static Guid ReadInstanceId()
    {
        string? claimed = Environment.GetEnvironmentVariable("Worker__InstanceId");
        if (string.IsNullOrWhiteSpace(claimed)) return Guid.NewGuid();
        return Guid.TryParse(claimed, out Guid id) && id != Guid.Empty
            ? id : throw new InvalidOperationException("Invalid Worker__InstanceId.");
    }
    public DateTime StartedAtUtc { get; } = clock.GetUtcNow().UtcDateTime;

    public void RecordCycle()
    {
        lock (_gate)
        {
            _cycleUtc = clock.GetUtcNow().UtcDateTime;
            _errorCode = null;
        }
    }

    public void RecordWork()
    {
        lock (_gate)
        {
            _workUtc = clock.GetUtcNow().UtcDateTime;
            _cycleUtc = _workUtc;
            _errorCode = null;
        }
    }

    public void RecordError(string errorCode)
    {
        // Explicit finite codes only; never persist exception messages or job payloads.
        if (errorCode is not ("worker_loop_failed" or "job_attempt_failed" or "lease_renew_failed"))
            throw new ArgumentException("Unrecognized safe heartbeat error code.");
        lock (_gate) _errorCode = errorCode;
    }

    public (DateTime? CycleUtc, DateTime? WorkUtc, string? ErrorCode) Read()
    {
        lock (_gate) return (_cycleUtc, _workUtc, _errorCode);
    }
}
