namespace Roblox.Trends.Application.Discovery;

public sealed record DiscoveryPlanStatus(string PlanKey, int WorkCount, int MaximumWorkItems,
	long Pending, long Deferred, long Running, long Completed, long Partial, long Failed, long Expired,
	long PendingPathReplays = 0);
