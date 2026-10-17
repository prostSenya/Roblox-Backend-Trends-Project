namespace Roblox.Trends.Infrastructure.Sources;

// Shared by all Charts clients in one process. Other processes/IP users have their own budgets.
public sealed class RobloxChartsThrottleState(TimeProvider timeProvider)
{
	internal SemaphoreSlim Gate { get; } = new(1, 1);
	internal DateTimeOffset NextAllowedUtc { get; private set; } = DateTimeOffset.MinValue;

	internal void Defer(TimeSpan delay)
	{
		if (delay <= TimeSpan.Zero) return;
		var now = timeProvider.GetUtcNow();
		var until = delay >= DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue : now + delay;
		if (until > NextAllowedUtc) NextAllowedUtc = until;
	}
}
