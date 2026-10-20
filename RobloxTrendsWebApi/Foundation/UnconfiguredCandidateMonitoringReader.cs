using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Api.Foundation;

public sealed class UnconfiguredCandidateMonitoringReader : ICandidateMonitoringReader
{
    public Task<RetainedQualificationSummary> GetRetainedQualificationAsync(CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Database is not configured.");

    public Task<CandidateMonitoringStatus> GetStatusAsync(bool enabled, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Database is not configured.");

    public Task<CandidateGameMonitoringStatus> GetGameStatusAsync(long universeId, bool enabled,
        CancellationToken cancellationToken) => throw new InvalidOperationException("Database is not configured.");
}
