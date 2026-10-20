namespace Roblox.Trends.Application.Monitoring;

/// <summary>Explicit configuration only; not evidence of a running supervisor or a child process.
/// A declaration expires at its configured UTC instant and never alone proves `missing`.</summary>
public sealed record ExpectedWorkerDeclaration(string Role, string? SourceId, DateTime ExpiresAtUtc);

public sealed record MonitoringExpectedWorkersPolicy(IReadOnlyList<ExpectedWorkerDeclaration> Declarations)
{
    public static MonitoringExpectedWorkersPolicy Empty { get; } = new([]);
}
