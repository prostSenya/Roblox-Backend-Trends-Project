extern alias worker;

using Microsoft.Extensions.Configuration;
using Xunit;
using PeriodicResearchSettings = worker::Roblox.Trends.Worker.PeriodicResearchSettings;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;

namespace Roblox.Trends.Persistence.Tests;

public sealed class PeriodicResearchSettingsTests
{
	[Fact]
	public void DefaultsAreDisabledAndNoProviderIsActivated()
	{
		var value = PeriodicResearchSettings.Read(Config(), Settings());
		Assert.False(value.AnyEnabled);
		Assert.Empty(value.Discovery.ManualSearchQueries);
	}

	[Theory]
	[InlineData("analysis", "roblox")]
	[InlineData("export", "roblox")]
	[InlineData("collection", "youtube")]
	public void UnrelatedWorkerRolesCannotActivateRobloxResearch(string role, string source)
	{
		Assert.False(PeriodicResearchSettings.Read(Config(("Search:Enabled", "true"), ("Lifecycle:Enabled", "true")),
			Settings() with { Role = role, SourceId = source }).AnyEnabled);
	}

	[Theory]
	[InlineData("Search")]
	[InlineData("Recommendations")]
	[InlineData("Developer")]
	public void EveryNetworkFamilyRequiresTheSharedBudget(string family) =>
		Assert.Throws<InvalidOperationException>(() => PeriodicResearchSettings.Read(Config((family + ":Enabled", "true")), Settings()));

	[Fact]
	public void SearchDefaultsAndCombinedLimitAreExplicit()
	{
		IConfiguration automatic = Config(("Search:Enabled", "true"), ("budget", "true"));
		Assert.Equal(3, PeriodicResearchSettings.Read(automatic, Settings()).Discovery.GeneratedSearchQueries);
		IConfiguration manual = Config(("Search:Enabled", "true"), ("Search:Queries", "Obby;Pet Simulator"), ("budget", "true"));
		Assert.Equal(0, PeriodicResearchSettings.Read(manual, Settings()).Discovery.GeneratedSearchQueries);
		Assert.Throws<ArgumentException>(() => PeriodicResearchSettings.Read(
			Config(("Search:Enabled", "true"), ("Search:Queries", "Obby;Pet Simulator"),
				("Search:GeneratedQueries", "2"), ("budget", "true")), Settings()));
	}

	[Fact]
	public void LifecycleIsDatabaseOnlyAndOnlyRunsOnScheduler()
	{
		IConfiguration configuration = Config(("Lifecycle:Enabled", "true"));
		Assert.True(PeriodicResearchSettings.Read(configuration, Settings()).CaptureLifecycle);
		Assert.False(PeriodicResearchSettings.Read(configuration, Settings() with { Role = "collection" }).AnyEnabled);
	}

	private static WorkerSettings Settings() => new("scheduler", "roblox", TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5));

	private static IConfiguration Config(params (string Key, string Value)[] values) => new ConfigurationBuilder()
		.AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(value.Key == "budget"
			? "Roblox:SharedBudget:Enabled" : "Worker:ResearchSchedule:" + value.Key, value.Value))).Build();
}
