using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Api.Foundation;

public sealed class UnconfiguredChartsMonitoringReader : IChartsMonitoringReader
{
    public Task<ChartsMonitoringStatus> GetStatusAsync(CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Database is not configured.");
}
