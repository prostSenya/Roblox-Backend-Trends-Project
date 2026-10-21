using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CurrentClassificationRankingTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Theory]
	[InlineData("mechanic")]
	[InlineData("theme")]
	public async Task CurrentRankingCountsDistinctLiveAcceptedGamesBeforeOrderingAndPaging(string labelType)
	{
		DateTime now = new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
		var clock = new MutableTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		GameRow[] games = Enumerable.Range(1, 9).Select(id => Game(id, now)).ToArray();
		games[2].ExpiresAtUtc = now.AddTicks(10); // One PostgreSQL microsecond after the first read's cutoff.
		games[3].ExpiresAtUtc = now;
		games[8].ExpiresAtUtc = now.AddTicks(-10);
		db.Games.AddRange(games);

		// Insert backwards and use a larger cohort for the final label: neither insertion order nor count order is the contract.
		List<ClassificationRow> labels = Enumerable.Range(0, 30).Reverse()
			.Select(index => Label(1, labelType, $"label-{index:D2}", now)).ToList();
		labels.AddRange([
			Label(1, labelType, "z-shared", now),
			Label(1, labelType, "z-shared", now), // Different review rows for the same game count once.
			Label(2, labelType, "z-shared", now),
			Label(3, labelType, "z-shared", now, expires: now.AddTicks(10)),
			Label(5, labelType, "z-shared", now, status: "suggested"),
			Label(6, labelType, "z-shared", now, status: "rejected"),
			Label(7, labelType, "z-shared", now, current: false),
			Label(8, labelType, "z-shared", now, expires: now),
			Label(4, labelType, "z-shared", now),
			Label(9, labelType, "z-shared", now),
			Label(999, labelType, "z-shared", now),
			Label(8, labelType, "z-shared", now, targetKind: "external_entity")
		]);
		// These labels sort before every valid label; they must disappear before total/offset/limit are applied.
		labels.AddRange([
			Label(5, labelType, "a-suggested", now, status: "suggested"),
			Label(6, labelType, "a-rejected", now, status: "rejected"),
			Label(7, labelType, "a-stale-evidence", now, current: false),
			Label(8, labelType, "a-expired-label", now, expires: now),
			Label(4, labelType, "a-expired-game", now),
			Label(9, labelType, "a-before-cutoff-game", now),
			Label(999, labelType, "a-missing-game", now),
			Label(8, labelType, "a-external-target", now, targetKind: "external_entity"),
			Label(1, labelType == "mechanic" ? "theme" : "mechanic", "a-other-label-type", now)
		]);
		db.Classifications.AddRange(labels);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		ITrendCatalog catalog = new PostgresTrendCatalog(db);

		PagedResult<RankingValue> first = await ReadRankingAsync(catalog, labelType, 1);
		PagedResult<RankingValue> last = await ReadRankingAsync(catalog, labelType, 2);
		PagedResult<RankingValue> empty = await ReadRankingAsync(catalog, labelType, 3);
		AssertPage(first, 1, Enumerable.Range(0, 25).Select(index => $"label-{index:D2}"));
		AssertPage(last, 2, [.. Enumerable.Range(25, 5).Select(index => $"label-{index:D2}"), "z-shared"]);
		AssertPage(empty, 3, []);
		Assert.All(first.Items.Concat(last.Items).Where(row => row.Label != "z-shared"), row => Assert.Equal(1, row.GameCount));
		Assert.Equal(3, Assert.Single(last.Items, row => row.Label == "z-shared").GameCount);
		Assert.Equal(31, first.Items.Concat(last.Items).Select(row => row.Label).Distinct(StringComparer.Ordinal).Count());
		Assert.DoesNotContain(first.Items.Concat(last.Items), row => row.Label.StartsWith("a-", StringComparison.Ordinal));

		// Expiry is immediately observable at the exact boundary, before any deletion or mutation.
		int storedClassifications = await db.Classifications.IgnoreQueryFilters().CountAsync();
		clock.UtcNow = now.AddTicks(10);
		PagedResult<RankingValue> afterExpiry = await ReadRankingAsync(catalog, labelType, 2);
		AssertPage(afterExpiry, 2, [.. Enumerable.Range(25, 5).Select(index => $"label-{index:D2}"), "z-shared"]);
		Assert.Equal(2, Assert.Single(afterExpiry.Items, row => row.Label == "z-shared").GameCount);
		Assert.Equal(storedClassifications, await db.Classifications.IgnoreQueryFilters().CountAsync());
		Assert.Equal(9, await db.Games.IgnoreQueryFilters().CountAsync());
		Assert.True(await db.Games.IgnoreQueryFilters().AnyAsync(game => game.UniverseId == 3 && game.ExpiresAtUtc == clock.UtcNow));
	}

	private static async Task<PagedResult<RankingValue>> ReadRankingAsync(ITrendCatalog catalog, string labelType, int page)
	{
		if (labelType == "mechanic")
		{
			BackendResult<PagedResult<MechanicRowDto>> result = await catalog.GetMechanicsAsync(new PageQuery(page, 25), default);
			Assert.Equal(BackendResultKind.Success, result.Kind);
			PagedResult<MechanicRowDto> value = Assert.IsType<PagedResult<MechanicRowDto>>(result.Value);
			return new(value.Items.Select(row => new RankingValue(row.Mechanic, row.GameCount, row.GrowthScore, row.OpportunityScore, row.Phase, row.Confidence)).ToArray(),
				value.Page, value.PageSize, value.TotalCount);
		}
		BackendResult<PagedResult<ThemeRowDto>> themes = await catalog.GetThemesAsync(new PageQuery(page, 25), default);
		Assert.Equal(BackendResultKind.Success, themes.Kind);
		PagedResult<ThemeRowDto> themePage = Assert.IsType<PagedResult<ThemeRowDto>>(themes.Value);
		return new(themePage.Items.Select(row => new RankingValue(row.Theme, row.GameCount, row.GrowthScore, row.OpportunityScore, row.Phase, row.Confidence)).ToArray(),
			themePage.Page, themePage.PageSize, themePage.TotalCount);
	}

	private static void AssertPage(PagedResult<RankingValue> page, int expectedPage, IEnumerable<string> labels)
	{
		Assert.Equal(expectedPage, page.Page);
		Assert.Equal(25, page.PageSize);
		Assert.Equal(31, page.TotalCount);
		Assert.Equal(labels, page.Items.Select(row => row.Label));
		Assert.All(page.Items, row =>
		{
			Assert.Null(row.GrowthScore);
			Assert.Null(row.OpportunityScore);
			Assert.Equal("insufficient_history", row.Phase);
			Assert.Equal("low", row.Confidence);
		});
	}

	private static GameRow Game(long id, DateTime now) => new()
	{
		UniverseId = id, Name = $"Ranking fixture {id}", DeveloperName = "Synthetic creator", FirstSeenAtUtc = now.AddDays(-1),
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(10)
	};

	private static ClassificationRow Label(long id, string labelType, string label, DateTime now, string status = "accepted", bool current = true,
		DateTime? expires = null, string targetKind = "game") => new()
	{
		Id = Guid.NewGuid(), TargetKind = targetKind, TargetId = id.ToString(CultureInfo.InvariantCulture), LabelType = labelType,
		LabelValue = label, Confidence = "manual", Source = "fixture-review", Status = status, EvidenceCurrent = current,
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = expires ?? now.AddDays(2)
	};

	private sealed record RankingValue(string Label, int GameCount, decimal? GrowthScore, decimal? OpportunityScore, string Phase, string Confidence);

	private sealed class MutableTimeProvider(DateTime now) : TimeProvider
	{
		public DateTime UtcNow { get; set; } = now;
		public override DateTimeOffset GetUtcNow() => new(UtcNow);
	}
}
