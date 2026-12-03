namespace Roblox.Trends.Worker;

/// <summary>A local permit wait is not a failed execution. Provider failures remain bounded retries.</summary>
internal static class LocalQuotaDeferral
{
	public static bool TryGetRetryAt(string reason, DateTime? requestedUtc, DateTime nowUtc, out DateTime retryAtUtc)
	{
		retryAtUtc = default;
		if (reason != "shared_rate_limited"
			|| requestedUtc is { Kind: not DateTimeKind.Utc }
			|| requestedUtc - nowUtc > TimeSpan.FromDays(1))
			return false;
		// Missing or elapsed evidence still requires a positive delay; never spin on an immediately claimable job.
		DateTime floor = nowUtc.AddSeconds(1);
		retryAtUtc = requestedUtc is { } requested && requested > floor ? requested : floor;
		return true;
	}
}
