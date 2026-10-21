using Roblox.Trends.Application.Discovery;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class PeriodicDiscoveryPolicyTests
{
	[Theory]
	[InlineData("roblox_search", 0, 0)]
	[InlineData("roblox_search", 5, 0)]
	[InlineData("roblox_search", 6, 6)]
	[InlineData("roblox_search", 23, 18)]
	[InlineData("roblox_recommendations", 12, 12)]
	[InlineData("roblox_developer", 23, 0)]
	public void WindowIsCurrentUtcBucket(string source, int hour, int expectedHour)
	{
		DateTime day = new(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc);
		Assert.Equal(day.AddHours(expectedHour), PeriodicDiscoveryPolicy.WindowStartUtc(source, day.AddHours(hour).AddMinutes(59)));
	}

	[Theory]
	[InlineData("roblox_search", 6, 7)]
	[InlineData("roblox_recommendations", 6, 7)]
	[InlineData("roblox_developer", 2, 25)]
	public void ApprovedPlanBoundsAndExpiryCoverTheWholeWindow(string source, int work, int expiryHours)
	{
		DateTime now = new(2026, 10, 21, 0, 10, 0, DateTimeKind.Utc);
		DiscoveryWorkPlan plan = PeriodicDiscoveryPolicy.CreatePlan(source, Configuration(), now);
		Assert.Equal(work, plan.MaximumWorkItems);
		Assert.Equal(now.Date.AddHours(expiryHours), plan.ExpiresAtUtc);
		Assert.True(plan.ExpiresAtUtc > PeriodicDiscoveryPolicy.WindowStartUtc(source, now).AddHours(expiryHours - 1));
	}

	[Fact]
	public void EquivalentManualConfigurationHasStableIdentityAndUnrelatedFlagsDoNotRestartAPlan()
	{
		DateTime now = new(2026, 10, 21, 12, 30, 0, DateTimeKind.Utc);
		var one = new PeriodicDiscoveryConfiguration(true, true, true, ["Pet  Simulator", "Obby"], 0);
		var two = new PeriodicDiscoveryConfiguration(true, false, false, ["ＯＢＢＹ", "pet simulator"], 0);
		DiscoveryWorkPlan first = PeriodicDiscoveryPolicy.CreatePlan("roblox_search", one, now);
		DiscoveryWorkPlan second = PeriodicDiscoveryPolicy.CreatePlan("roblox_search", two, now.AddMinutes(20));
		Assert.Equal(first, second);
		Assert.Equal(PeriodicDiscoveryPolicy.SearchSessionId(first), PeriodicDiscoveryPolicy.SearchSessionId(second));
		Assert.NotEqual(Guid.Empty, Guid.Parse(PeriodicDiscoveryPolicy.SearchSessionId(first)));
		Assert.NotEqual(first.PlanKey, PeriodicDiscoveryPolicy.CreatePlan("roblox_search", one, now.AddHours(6)).PlanKey);
		Assert.NotEqual(first.PlanKey, PeriodicDiscoveryPolicy.CreatePlan("roblox_search", one with { GeneratedSearchQueries = 1 }, now).PlanKey);
		Assert.Equal(PeriodicDiscoveryPolicy.CreatePlan("roblox_recommendations", one, now),
			PeriodicDiscoveryPolicy.CreatePlan("roblox_recommendations", two, now));
	}

	[Theory]
	[InlineData("roblox_search")]
	[InlineData("roblox_recommendations")]
	[InlineData("roblox_developer")]
	public void ExecutorOnlyConsidersCurrentAndStillAlivePreviousOccurrence(string source)
	{
		DateTime boundary = new(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc);
		var configuration = Configuration();
		IReadOnlyList<DiscoveryWorkPlan> grace = PeriodicDiscoveryPolicy.ActivePlans(source, configuration, boundary.AddMinutes(59));
		Assert.Equal(2, grace.Count);
		Assert.Equal(boundary.AddHours(1), grace[0].ExpiresAtUtc);
		Assert.Equal(PeriodicDiscoveryPolicy.CreatePlan(source, configuration, boundary), grace[1]);
		Assert.Single(PeriodicDiscoveryPolicy.ActivePlans(source, configuration, boundary.AddHours(1)));
		Assert.Single(PeriodicDiscoveryPolicy.ActivePlans(source, configuration, boundary.AddHours(1).AddDays(10)));
	}

	[Theory]
	[InlineData(4, 59, false)]
	[InlineData(5, 0, true)]
	[InlineData(59, 59, true)]
	public void DailyCaptureStartsAtFiveMinutesUtc(int minute, int second, bool expected)
	{
		Assert.Equal(expected, PeriodicDiscoveryPolicy.IsLifecycleCaptureDue(new(2026, 10, 21, 0, minute, second, DateTimeKind.Utc)));
	}

	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("pet\nsimulator")]
	[InlineData("pet\tsimulator")]
	public void InvalidPhrasesAreRejectedBeforeStaging(string phrase) =>
		Assert.Throws<ArgumentException>(() => PeriodicDiscoveryPolicy.NormalizeManualQueries([phrase]));

	[Fact]
	public void BoundsAndUtcAreValidatedWithoutProviderCalls()
	{
		Assert.Throws<ArgumentException>(() => PeriodicDiscoveryPolicy.NormalizeManualQueries([new string('a', 129)]));
		Assert.Throws<ArgumentException>(() => PeriodicDiscoveryPolicy.Validate(Configuration() with { ManualSearchQueries = ["a", "b"], GeneratedSearchQueries = 2 }));
		Assert.Throws<ArgumentException>(() => PeriodicDiscoveryPolicy.Validate(Configuration() with { GeneratedSearchQueries = -1 }));
		Assert.Throws<ArgumentException>(() => PeriodicDiscoveryPolicy.WindowStartUtc("roblox_search", DateTime.Now));
		Assert.Throws<ArgumentException>(() => PeriodicDiscoveryPolicy.WindowStartUtc("youtube", DateTime.UtcNow));
		Assert.Throws<ArgumentException>(() => PeriodicDiscoveryPolicy.IsLifecycleCaptureDue(DateTime.Now));
	}

	private static PeriodicDiscoveryConfiguration Configuration() => new(true, true, true, ["Pet Simulator"], 0);
}
