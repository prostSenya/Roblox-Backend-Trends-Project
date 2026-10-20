using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Read-only composition of existing retained early signals and immutable lifecycle captures.
/// Same scoped DbContext is used sequentially; neither reader writes captures or calls Roblox.
/// </summary>
public sealed class PostgresTrendOpportunityReader(
    IEarlyTrendSignalReader signals, ITrendLifecycleStore lifecycle, TimeProvider clock)
    : ITrendOpportunityReader
{
    public async Task<TrendOpportunityReport> ReadAsync(string labelType, string metric, int days,
        int historyDays, int limit, CancellationToken cancellationToken)
    {
        if (labelType is not ("mechanic" or "theme") || metric is not ("visits" or "ccu")
            || !GameGrowthPolicy.PeriodsInDays.Contains(days)
            || historyDays is < 1 or > TrendLifecyclePolicy.MaximumHistoryDays
            || limit is < 1 or > TrendOpportunityPolicy.MaximumResults)
            throw new ArgumentException("Invalid opportunity query.");

        DateTime nowUtc = clock.GetUtcNow().UtcDateTime;
        EarlySignalReport early = await signals.ReadAsync(labelType, metric, days, nowUtc, cancellationToken);
        // No lifecycle rows are written from a read request. Empty capture history is valid.
        TrendLifecycleReport history = await lifecycle.ReadAsync(labelType, metric, days, historyDays,
            cancellationToken);
        return TrendOpportunityEvaluator.Build(early, history, nowUtc, limit);
    }
}
