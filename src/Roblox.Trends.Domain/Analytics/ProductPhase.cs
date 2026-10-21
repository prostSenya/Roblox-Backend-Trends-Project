namespace Roblox.Trends.Domain.Analytics;

public sealed record ProductPhase(string Phase, decimal? RelativeVelocityChange,
	bool PendingAnomalyReview, string? Reason);
