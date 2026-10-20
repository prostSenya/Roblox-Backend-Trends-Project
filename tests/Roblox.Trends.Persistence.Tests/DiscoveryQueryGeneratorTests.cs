using Roblox.Trends.Application.Discovery;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class DiscoveryQueryGeneratorTests
{
	[Fact]
	public async Task EmptyCatalogHasExplicitBootstrapStatusAndNoManualDictionary()
	{
		var result = await new DiscoveryQueryGenerator(new Stub([])).GenerateAsync(20, default);
		Assert.Equal("no_retained_metadata", result.Status);
		Assert.Empty(result.Queries);
	}

	[Fact]
	public async Task DeterministicUnicodeTermsPreserveTwoIndependentLineages()
	{
		var now = DateTime.UtcNow;
		var seeds = new[]
		{
			Seed(3, "Магический Паркур!", "Adventure", now.AddMinutes(-1)),
			Seed(7, "Магический Паркур", "Adventure", now.AddMinutes(-2))
		};
		var generator = new DiscoveryQueryGenerator(new Stub(seeds));
		var first = await generator.GenerateAsync(30, default);
		var second = await generator.GenerateAsync(30, default);
		Assert.Equal(first.Queries.Select(q => q.Key), second.Queries.Select(q => q.Key));
		var query = Assert.Single(first.Queries, q => q.Query == "магический паркур");
		Assert.Equal(2, query.Lineage.Count);
		Assert.Null(query.Language); // Language is unknown; not inferred from script.
		Assert.All(query.Lineage, source => Assert.True(source.ExpiresAtUtc > now));
	}

	[Fact]
	public async Task GeneratorDoesNotRepeatExactArrivingSearchQuery()
	{
		var now = DateTime.UtcNow;
		var seed = Seed(12, "Steal Brainrot", "Simulation", now.AddMinutes(-1)) with
		{
			SourceId = "roblox_search", ArrivedByQuery = "steal brainrot"
		};
		var result = await new DiscoveryQueryGenerator(new Stub([seed])).GenerateAsync(50, default);
		Assert.DoesNotContain(result.Queries, query => query.Query == "steal brainrot");
		Assert.Contains(result.Queries, query => query.Query == "brainrot");
	}

	[Fact]
	public async Task BoundsExpiredEvidenceNoiseAndSmallDictionary()
	{
		var now = DateTime.UtcNow;
		var seeds = Enumerable.Range(1, 30).Select(id => Seed(id, $"Magic Variant{id} Simulator", "Action", now.AddSeconds(-id)))
			.Concat([Seed(100, "Game [UPDATE]", null, now.AddMinutes(-1)),
				Seed(101, "Very Old Game", "Action", now.AddDays(-47)) with { ExpiresAtUtc = now.AddDays(-1) }]).ToArray();
		var result = await new DiscoveryQueryGenerator(new Stub(seeds)).GenerateAsync(5, default);
		Assert.Equal(5, result.Queries.Count);
		Assert.True(result.Truncated);
		Assert.Equal("bounded", result.Status);
		Assert.DoesNotContain(result.Queries.SelectMany(x => x.Lineage), x => x.UniverseId == 101);
	}

	private static DiscoveryQuerySeed Seed(long id, string title, string? genre, DateTime seen)
		=> new(id, title, genre, id.ToString("x64"), seen, seen.AddDays(45), "roblox_charts");

	private sealed class Stub(IReadOnlyList<DiscoveryQuerySeed> items) : IDiscoveryQuerySeedSource
	{
		public Task<IReadOnlyList<DiscoveryQuerySeed>> ReadRetainedSeedsAsync(int limit, CancellationToken cancellationToken)
			=> Task.FromResult<IReadOnlyList<DiscoveryQuerySeed>>(items.Take(limit).ToArray());
	}
}
