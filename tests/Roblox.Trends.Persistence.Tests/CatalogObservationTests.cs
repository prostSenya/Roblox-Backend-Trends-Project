using System.Globalization;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CatalogObservationTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private const long UniverseIdValue = 123;

	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Theory]
	[InlineData(0, 0)]
	[InlineData(899, 7)]
	[InlineData(900, 7)]
	[InlineData(900, int.MaxValue)]
	public async Task CurrentObservedGlobalRobloxCcuIsVisibleThroughTheFifteenMinuteBoundary(int ageSeconds, int value)
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext(new FixedTimeProvider(now));
		db.Games.Add(Game(now));
		db.GameObservations.Add(Ccu(value, now.AddSeconds(-ageSeconds), now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		await AssertListAndDetailCcuAsync(db, value);
	}

	[Theory]
	[InlineData("stale")]
	[InlineData("wrong_source")]
	[InlineData("estimated")]
	[InlineData("noninstant_start")]
	[InlineData("noninstant_end")]
	[InlineData("region")]
	[InlineData("language")]
	[InlineData("future_observed")]
	[InlineData("future_collected")]
	[InlineData("collected_before_observed")]
	[InlineData("fractional")]
	[InlineData("negative")]
	[InlineData("out_of_range")]
	[InlineData("wrong_metric")]
	[InlineData("wrong_unit")]
	[InlineData("wrong_entity_kind")]
	[InlineData("wrong_entity_id")]
	[InlineData("expired")]
	public async Task IneligibleObservationIsNotPublishedAsCurrentCcu(string scenario)
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext(new FixedTimeProvider(now));
		db.Games.Add(Game(now));
		db.GameObservations.Add(IneligibleCcu(scenario, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		await AssertListAndDetailCcuAsync(db, null);
	}

	[Theory]
	[InlineData("wrong_source")]
	[InlineData("estimated")]
	[InlineData("noninstant_start")]
	[InlineData("noninstant_end")]
	[InlineData("region")]
	[InlineData("language")]
	[InlineData("future_observed")]
	[InlineData("future_collected")]
	[InlineData("collected_before_observed")]
	[InlineData("fractional")]
	[InlineData("negative")]
	[InlineData("out_of_range")]
	[InlineData("wrong_entity_kind")]
	[InlineData("wrong_entity_id")]
	public async Task NewerIneligibleObservationDoesNotMaskTheLatestEligibleMeasurement(string scenario)
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext(new FixedTimeProvider(now));
		db.Games.Add(Game(now));
		db.GameObservations.AddRange(Ccu(7m, now.AddMinutes(-2), now), IneligibleCcu(scenario, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		await AssertListAndDetailCcuAsync(db, 7);
	}

	[Fact]
	public async Task LatestEligibleObservationWinsOverOlderRetainedCcu()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext(new FixedTimeProvider(now));
		db.Games.Add(Game(now));
		db.GameObservations.AddRange(Ccu(99m, now.AddMinutes(-10), now), Ccu(0m, now.AddMinutes(-1), now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		await AssertListAndDetailCcuAsync(db, 0);
	}

	[Fact]
	public async Task ConflictingLatestMeasurementsDoNotChooseAnArbitraryValueOrFallBackToAnOlderValue()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext(new FixedTimeProvider(now));
		db.Games.Add(Game(now));
		db.GameObservations.AddRange(Ccu(3m, now.AddMinutes(-2), now),
			Ccu(7m, now.AddMinutes(-1), now), Ccu(9m, now.AddMinutes(-1), now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		await AssertListAndDetailCcuAsync(db, null);
	}

	[Fact]
	public async Task EqualLatestMeasurementsDoNotBecomeAFalseConflict()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext(new FixedTimeProvider(now));
		db.Games.Add(Game(now));
		db.GameObservations.AddRange(Ccu(7m, now.AddMinutes(-1), now), Ccu(7m, now.AddMinutes(-1), now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		await AssertListAndDetailCcuAsync(db, 7);
	}

	private static async Task AssertListAndDetailCcuAsync(TrendsDbContext db, int? expected)
	{
		var catalog = new PostgresTrendCatalog(db);
		PagedResult<GameListItemDto> page = Assert.IsType<PagedResult<GameListItemDto>>(
			(await catalog.GetGamesAsync(new GameQuery(new PageQuery(1, 25), null, null, null), default)).Value);
		GameListItemDto listed = Assert.Single(page.Items);
		GameDetailsDto details = Assert.IsType<GameDetailsDto>(
			(await catalog.GetGameAsync(new UniverseId(UniverseIdValue), default)).Value);

		Assert.Equal(UniverseIdValue, listed.UniverseId);
		Assert.Equal(listed.UniverseId, details.Game.UniverseId);
		Assert.Equal(expected, listed.CcuNow);
		Assert.Equal(expected, details.Game.CcuNow);
	}

	private static GameObservationRow IneligibleCcu(string scenario, DateTime now)
	{
		GameObservationRow observation = Ccu(99m, now.AddMinutes(-1), now);
		switch (scenario)
		{
			case "stale":
				observation.ObservedAtUtc = now.AddMinutes(-15).AddMilliseconds(-1);
				observation.WindowStartUtc = observation.ObservedAtUtc;
				observation.WindowEndUtc = observation.ObservedAtUtc;
				observation.CollectedAtUtc = observation.ObservedAtUtc;
				break;
			case "wrong_source": observation.SourceId = "other_source"; break;
			case "estimated": observation.DataQuality = "estimated"; break;
			case "noninstant_start": observation.WindowStartUtc = observation.ObservedAtUtc.AddSeconds(-1); break;
			case "noninstant_end": observation.WindowEndUtc = observation.ObservedAtUtc.AddSeconds(1); break;
			case "region": observation.Region = "US"; break;
			case "language": observation.Language = "en"; break;
			case "future_observed":
				observation.ObservedAtUtc = now.AddSeconds(1);
				observation.WindowStartUtc = observation.ObservedAtUtc;
				observation.WindowEndUtc = observation.ObservedAtUtc;
				observation.CollectedAtUtc = observation.ObservedAtUtc;
				break;
			case "future_collected": observation.CollectedAtUtc = now.AddSeconds(1); break;
			case "collected_before_observed": observation.CollectedAtUtc = observation.ObservedAtUtc.AddSeconds(-1); break;
			case "fractional": observation.Value = 7.5m; break;
			case "negative": observation.Value = -1m; break;
			case "out_of_range": observation.Value = (decimal)int.MaxValue + 1; break;
			case "wrong_metric": observation.MetricKey = "visits"; break;
			case "wrong_unit": observation.UnitScale = "count"; break;
			case "wrong_entity_kind": observation.EntityKind = "video"; break;
			case "wrong_entity_id": observation.ExternalEntityId = "456"; break;
			case "expired": observation.ExpiresAtUtc = now; break;
			default: throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown observation fixture.");
		}
		return observation;
	}

	private static DateTime UtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);

	private static GameRow Game(DateTime now) => new()
	{
		UniverseId = UniverseIdValue, Name = "Observed game", DeveloperName = "Creator", FirstSeenAtUtc = now.AddDays(-1),
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};

	private static GameObservationRow Ccu(decimal value, DateTime observedAtUtc, DateTime now) => new()
	{
		Id = Guid.NewGuid(), SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
		UniverseId = UniverseIdValue, SourceId = "roblox", ExternalEntityId = UniverseIdValue.ToString(CultureInfo.InvariantCulture),
		EntityKind = "game", MetricKey = "ccu", Value = value, UnitScale = "concurrent_players",
		WindowStartUtc = observedAtUtc, WindowEndUtc = observedAtUtc, ObservedAtUtc = observedAtUtc, CollectedAtUtc = observedAtUtc,
		DataQuality = "observed", Provenance = $"catalog-test:{Guid.NewGuid():N}", AdapterVersion = "test-v1",
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};

	private sealed class FixedTimeProvider(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now);
	}
}
