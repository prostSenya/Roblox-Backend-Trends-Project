using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ContentClassificationTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private static readonly Guid s_videoId = Guid.Parse("10000000-0000-0000-0000-000000000001");
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task GenerationPersistsExplainableSuggestionsAndReplayPreservesIdentityAndRetention()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		var service = new PostgresContentClassification(db);
		ClassificationBatchDto first = (await service.GenerateAsync(GenerateRequest(), default)).Value!;
		Assert.Equal(3, first.Items.Count);
		Assert.All(first.Items, row =>
		{
			Assert.Equal("suggested", row.Status);
			Assert.Equal("title-phrases-v1", row.Source);
			Assert.NotNull(row.Evidence);
			Assert.Null(row.ReviewedBy);
		});
		Assert.Equal("1", Assert.Single(first.Items, row => row.LabelType == "game_link").LabelValue);
		ClassificationBatchDto second = (await service.GenerateAsync(GenerateRequest(), default)).Value!;
		Assert.Equal(first.Items.Select(row => (row.Id, row.PersistedAtUtc, row.ExpiresAtUtc)),
			second.Items.Select(row => (row.Id, row.PersistedAtUtc, row.ExpiresAtUtc)));
		Assert.Equal(3, await db.Classifications.CountAsync());
	}

	[Fact]
	public async Task RejectedGenerationCannotResurrectAndDecisionReplayDoesNotOverwriteAttribution()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		var service = new PostgresContentClassification(db);
		ClassificationSuggestionDto row = Assert.Single((await service.GenerateAsync(new([1], [s_videoId], []), default)).Value!.Items);
		ClassificationSuggestionDto rejected = (await service.ReviewAsync(row.Id, new("reject", "suggested", "Alice", "ambiguous context"), default)).Value!;
		ClassificationSuggestionDto replay = (await service.ReviewAsync(row.Id, new("reject", "suggested", "Bob", "overwrite"), default)).Value!;
		Assert.Equal(rejected, replay);
		ClassificationSuggestionDto regenerated = Assert.Single((await service.GenerateAsync(new([1], [s_videoId], []), default)).Value!.Items);
		Assert.Equal("rejected", regenerated.Status);
		Assert.Equal("Alice", regenerated.ReviewedBy);
		Assert.Equal(row.ExpiresAtUtc, regenerated.ExpiresAtUtc);
	}

	[Fact]
	public async Task ManualProposalNeedsReviewAndCorrectionsRequireExpectedStatus()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		var service = new PostgresContentClassification(db);
		ClassificationSuggestionDto row = (await service.ProposeAsync(new("game", "1", "mechanic", "adventure", "Reviewed actual gameplay"), default)).Value!;
		Assert.Equal("suggested", row.Status);
		Assert.Equal("manual-v1", row.Source);
		Assert.Equal("Reviewed actual gameplay", row.Evidence!.MatchedText);
		ClassificationSuggestionDto accepted = (await service.ReviewAsync(row.Id, new("accept", "suggested", "Alice"), default)).Value!;
		Assert.Equal("accepted", accepted.Status);
		Assert.Equal("manual", accepted.Confidence);
		Assert.Equal(BackendResultKind.Conflict, (await service.ReviewAsync(row.Id, new("reject", "suggested", "Bob"), default)).Kind);
		ClassificationSuggestionDto corrected = (await service.ReviewAsync(row.Id, new("reject", "accepted", "Bob", "correction"), default)).Value!;
		Assert.Equal("rejected", corrected.Status);
		Assert.Equal("Bob", corrected.ReviewedBy);
		Assert.Equal(row.PersistedAtUtc, corrected.PersistedAtUtc);
		Assert.Equal(row.ExpiresAtUtc, corrected.ExpiresAtUtc);
	}

	[Fact]
	public async Task OppositeConcurrentReviewsHaveExactlyOneWinner()
	{
		await SeedAsync();
		Guid id;
		await using (var seed = fixture.CreateContext())
		{
			id = (await new PostgresContentClassification(seed).ProposeAsync(new("game", "1", "theme", "pirates", "Manual evidence"), default)).Value!.Id;
		}
		await using var first = fixture.CreateContext();
		await using var second = fixture.CreateContext();
		BackendResult<ClassificationSuggestionDto>[] results = await Task.WhenAll(
			new PostgresContentClassification(first).ReviewAsync(id, new("accept", "suggested", "Alice"), default),
			new PostgresContentClassification(second).ReviewAsync(id, new("reject", "suggested", "Bob"), default));
		Assert.Single(results, result => result.Kind == BackendResultKind.Success);
		Assert.Single(results, result => result.Kind == BackendResultKind.Conflict);
	}

	[Fact]
	public async Task MetadataChangesBlockInitialReviewAndReplayWithoutSilentlyRevokingAcceptedFact()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		var service = new PostgresContentClassification(db);
		ClassificationSuggestionDto row = Assert.Single((await service.GenerateAsync(new([1], [s_videoId], []), default)).Value!.Items);
		Assert.Equal(BackendResultKind.Success, (await service.ReviewAsync(row.Id, new("accept", "suggested", "Alice"), default)).Kind);
		await db.ExternalEntities.Where(entity => entity.Id == s_videoId).ExecuteUpdateAsync(update => update.SetProperty(entity => entity.Title, "Changed title"));
		Assert.Equal(BackendResultKind.Conflict, (await service.ReviewAsync(row.Id, new("accept", "suggested", "Bob"), default)).Kind);
		Assert.Equal("accepted", (await db.Classifications.AsNoTracking().SingleAsync()).Status);
		ClassificationSuggestionDto newRow = (await service.ProposeAsync(new("external_entity", s_videoId.ToString("D"), "theme", "pirates", "New evidence"), default)).Value!;
		await db.ExternalEntities.Where(entity => entity.Id == s_videoId).ExecuteUpdateAsync(update => update.SetProperty(entity => entity.Title, "Changed again"));
		Assert.Equal(BackendResultKind.Conflict, (await service.ReviewAsync(newRow.Id, new("accept", "suggested", "Alice"), default)).Kind);
	}

	[Fact]
	public async Task RelatedGameMetadataFingerprintIsCheckedBeforeLinkApproval()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		var service = new PostgresContentClassification(db);
		ClassificationSuggestionDto row = (await service.ProposeAsync(new("external_entity", s_videoId.ToString("D"), "game_link", "1", "I watched the video"), default)).Value!;
		await db.Games.Where(game => game.UniverseId == 1).ExecuteUpdateAsync(update => update.SetProperty(game => game.Name, "Renamed game"));
		Assert.Equal(BackendResultKind.Conflict, (await service.ReviewAsync(row.Id, new("accept", "suggested", "Alice"), default)).Kind);
	}

	[Fact]
	public async Task StaleEvidenceCanBeRejectedOrPreviouslyAcceptedDecisionRevoked()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		var service = new PostgresContentClassification(db);
		ClassificationSuggestionDto first = (await service.ProposeAsync(new("game", "1", "theme", "pirates", "Manual evidence"), default)).Value!;
		ClassificationSuggestionDto second = (await service.ProposeAsync(new("game", "1", "mechanic", "adventure", "Manual evidence"), default)).Value!;
		await service.ReviewAsync(second.Id, new("accept", "suggested", "Alice"), default);
		await db.Games.Where(game => game.UniverseId == 1).ExecuteUpdateAsync(update => update.SetProperty(game => game.Name, "Renamed game"));
		Assert.Equal("rejected", (await service.ReviewAsync(first.Id, new("reject", "suggested", "Bob"), default)).Value!.Status);
		Assert.Equal("rejected", (await service.ReviewAsync(second.Id, new("reject", "accepted", "Bob"), default)).Value!.Status);
	}

	[Fact]
	public async Task LinkExpiryIsBoundedByBothParentsAndHiddenExactlyAtBoundary()
	{
		DateTime expiry = UtcNow().AddHours(1);
		await SeedAsync(expiry);
		await using var db = fixture.CreateContext();
		ClassificationSuggestionDto row = Assert.Single((await new PostgresContentClassification(db).GenerateAsync(new([1], [s_videoId], []), default)).Value!.Items);
		Assert.Equal(expiry, row.ExpiresAtUtc);
		await using var before = fixture.CreateContext(new FixedTimeProvider(expiry.AddTicks(-1)));
		Assert.Single((await new PostgresContentClassification(before).ListAsync(new(new()), default)).Value!.Items);
		await using var equal = fixture.CreateContext(new FixedTimeProvider(expiry));
		Assert.Empty((await new PostgresContentClassification(equal).ListAsync(new(new()), default)).Value!.Items);
	}

	[Fact]
	public async Task ExpiredRowsCannotBeReviewedOrRefreshedByReplayingAnOldDecision()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		var service = new PostgresContentClassification(db);
		ClassificationSuggestionDto row = (await service.ProposeAsync(new("game", "1", "theme", "pirates", "Manual evidence"), default)).Value!;
		await service.ReviewAsync(row.Id, new("accept", "suggested", "Alice"), default);
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE classifications SET persisted_at_utc = statement_timestamp() - INTERVAL '46 days', expires_at_utc = statement_timestamp() - INTERVAL '1 day' WHERE id = {row.Id}");
		Assert.Equal(BackendResultKind.NotFound, (await service.ReviewAsync(row.Id, new("accept", "accepted", "Alice"), default)).Kind);
		Assert.Empty((await service.ListAsync(new(new()), default)).Value!.Items);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ReviewRechecksExpiryAfterWaitingForParentOrClassificationLock(bool lockParent)
	{
		DateTime expiry = UtcNow().AddSeconds(2);
		await SeedAsync(expiry);
		Guid id;
		await using (var seed = fixture.CreateContext())
		{
			id = (await new PostgresContentClassification(seed).ProposeAsync(new("game", "1", "theme", "pirates", "Manual evidence"), default)).Value!.Id;
		}
		await using var blocker = new NpgsqlConnection(fixture.ConnectionString);
		await blocker.OpenAsync();
		await using var transaction = await blocker.BeginTransactionAsync();
		await using (var command = new NpgsqlCommand(lockParent ? "SELECT universe_id FROM games WHERE universe_id = 1 FOR UPDATE"
			: "SELECT id FROM classifications WHERE id = @id FOR UPDATE", blocker, transaction))
		{
			if (lockParent == false) { command.Parameters.AddWithValue("id", id); }
			await command.ExecuteScalarAsync();
		}
		await using var reviewDb = fixture.CreateContext();
		await reviewDb.Database.OpenConnectionAsync();
		int processId = ((NpgsqlConnection)reviewDb.Database.GetDbConnection()).ProcessID;
		Task<BackendResult<ClassificationSuggestionDto>> review = new PostgresContentClassification(reviewDb).ReviewAsync(id, new("accept", "suggested", "Alice"), default);
		await using var observer = new NpgsqlConnection(fixture.ConnectionString);
		await observer.OpenAsync();
		bool blocked = false;
		for (int attempt = 0; attempt < 100 && blocked == false; attempt++)
		{
			await using var probe = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_stat_activity WHERE pid = @pid AND wait_event_type = 'Lock')", observer);
			probe.Parameters.AddWithValue("pid", processId);
			blocked = (bool)(await probe.ExecuteScalarAsync())!;
			if (blocked == false) { await Task.Delay(10); }
		}
		Assert.True(blocked);
		TimeSpan remaining = expiry - DateTime.UtcNow + TimeSpan.FromMilliseconds(50);
		if (remaining > TimeSpan.Zero) { await Task.Delay(remaining); }
		await transaction.CommitAsync();
		Assert.Equal(BackendResultKind.NotFound, (await review).Kind);
		await using var inspect = fixture.CreateContext();
		Assert.Equal("suggested", (await inspect.Classifications.IgnoreQueryFilters().SingleAsync()).Status);
	}

	[Fact]
	public async Task ListAndContentQueriesFilterAndPageInPostgres()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		var service = new PostgresContentClassification(db);
		ClassificationSuggestionDto row = (await service.ProposeAsync(new("game", "1", "theme", "pirates", "Manual evidence"), default)).Value!;
		await service.GenerateAsync(GenerateRequest(), default);
		await service.ReviewAsync(row.Id, new("accept", "suggested", "Alice"), default);
		var accepted = (await service.ListAsync(new(new(1, 1), "accepted", "game", "1"), default)).Value!;
		Assert.Equal(1, accepted.TotalCount);
		Assert.Equal(row.Id, Assert.Single(accepted.Items).Id);
		var second = (await service.ListAsync(new(new(2, 1), "suggested"), default)).Value!;
		Assert.Equal(3, second.TotalCount);
		Assert.Single(second.Items);
		Assert.Equal(s_videoId, Assert.Single((await service.ReadContentAsync(new(), "youtube", default)).Value!.Items).Id);
		Assert.Empty((await service.ReadContentAsync(new(), "tiktok", default)).Value!.Items);
	}

	[Fact]
	public async Task MissingTargetsInvalidRulesAndOversizedBatchesLeaveNoPartialWrites()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		var service = new PostgresContentClassification(db);
		Assert.Equal(BackendResultKind.NotFound, (await service.GenerateAsync(new([1, 999], [s_videoId], []), default)).Kind);
		Assert.Equal(BackendResultKind.Invalid, (await service.GenerateAsync(new([1], [], [new("theme", "empty", ["---"])]), default)).Kind);
		Assert.Equal(BackendResultKind.NotFound, (await service.ProposeAsync(new("game", "999", "theme", "pirates", "Manual evidence"), default)).Kind);
		Assert.Equal(BackendResultKind.Invalid, (await service.ProposeAsync(new("game", "1", "game_link", "1", "Invalid target"), default)).Kind);
		Assert.Empty(await db.Classifications.ToArrayAsync());
	}

	[Fact]
	public async Task LegacyEmptyMetadataIsDiagnosticAndDoesNotBlockOtherTargets()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		await db.ExternalEntities.Where(row => row.Id == s_videoId).ExecuteUpdateAsync(update => update.SetProperty(row => row.Title, ""));
		var service = new PostgresContentClassification(db);
		var empty = await service.GenerateAsync(new([1], [s_videoId], []), default);
		Assert.Equal(BackendResultKind.Success, empty.Kind);
		Assert.Empty(empty.Value!.Items);
		Assert.Contains($"metadata_title_unavailable:external_entity:{s_videoId:D}", empty.Value.Diagnostics);
		var partial = await service.GenerateAsync(GenerateRequest(), default);
		Assert.Equal(BackendResultKind.Success, partial.Kind);
		Assert.Equal("2", Assert.Single(partial.Value!.Items).TargetId);
		Assert.Contains($"metadata_title_unavailable:external_entity:{s_videoId:D}", partial.Value.Diagnostics);
		var manual = await service.ProposeAsync(new("external_entity", s_videoId.ToString("D"), "theme", "pirates", "Watched the video manually"), default);
		Assert.Equal(BackendResultKind.Success, manual.Kind);
		Assert.Equal("", manual.Value!.Evidence!.TargetName);
		await db.Games.Where(row => row.UniverseId == 1).ExecuteUpdateAsync(update => update.SetProperty(row => row.Name, new string('x', 513)));
		var missingName = await service.GenerateAsync(new([1, 2], [], GenerateRequest().LabelRules), default);
		Assert.Equal(BackendResultKind.Success, missingName.Kind);
		Assert.Contains("metadata_title_unavailable:game:1", missingName.Value!.Diagnostics);
		Assert.Equal("2", Assert.Single(missingName.Value.Items).TargetId);
	}

	[Fact]
	public async Task FiveHundredSuggestionLimitIsAtomic()
	{
		await SeedAsync();
		await using var db = fixture.CreateContext();
		for (int id = 3; id <= 30; id++)
		{
			db.Games.Add(new GameRow { UniverseId = id, Name = "Simulator", DeveloperName = "Example" });
		}
		await db.SaveChangesAsync();
		ClassificationRuleDto[] rules = Enumerable.Range(1, 20).Select(index => new ClassificationRuleDto("mechanic", $"label{index}", ["simulator"])).ToArray();
		var result = await new PostgresContentClassification(db).GenerateAsync(new(Enumerable.Range(1, 30).Select(id => (long)id).ToArray(), [], rules), default);
		Assert.Equal(BackendResultKind.Invalid, result.Kind);
		Assert.Empty(await db.Classifications.ToArrayAsync());
	}

	[Fact]
	public async Task AdditiveMigrationDefaultsLegacyRowsToAcceptedAndPreservesTheirData()
	{
		await using var db = fixture.CreateContext();
		await db.GetService<IMigrator>().MigrateAsync("20261017114000_InitialPersistence");
		await db.Database.ExecuteSqlRawAsync("""
			INSERT INTO classifications (id, target_kind, target_id, label_type, label_value, confidence, source, persisted_at_utc, expires_at_utc)
			VALUES ('20000000-0000-0000-0000-000000000001', 'game', '1', 'mechanic', 'coop', 'manual', 'researcher',
			clock_timestamp(), clock_timestamp() + INTERVAL '1 day')
			""");
		await db.Database.MigrateAsync();
		ClassificationRow row = await db.Classifications.SingleAsync();
		Assert.Equal("accepted", row.Status);
		Assert.Equal("coop", row.LabelValue);
		Assert.Null(row.EvidenceJson);
		Assert.Null(row.ReviewedBy);
		Assert.Empty(await db.Database.GetPendingMigrationsAsync());
		await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE classifications SET status = 'auto_accepted'"));
	}

	private async Task SeedAsync(DateTime? gameExpiry = null)
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext();
		db.Games.AddRange(new GameRow
		{
			UniverseId = 1, Name = "Blox Fruits", DeveloperName = "Example", PersistedAtUtc = now.AddDays(-1),
			ExpiresAtUtc = gameExpiry ?? now.AddDays(40)
		}, new GameRow { UniverseId = 2, Name = "Tower Defense Simulator", DeveloperName = "Example" });
		db.ExternalEntities.Add(new ExternalEntityRow
		{
			Id = s_videoId, SourceId = "youtube", ExternalEntityId = "AbCdEfGhI_1", EntityKind = "video", Title = "Blox Fruits simulator battle",
			Url = "https://www.youtube.com/watch?v=AbCdEfGhI_1", PersistedAtUtc = now.AddHours(-1), ExpiresAtUtc = now.AddDays(41)
		});
		await db.SaveChangesAsync();
	}

	private static ClassificationGenerateRequestDto GenerateRequest() => new([1, 2], [s_videoId], [new("mechanic", "simulator", ["simulator"])]);
	private static DateTime UtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
	private sealed class FixedTimeProvider(DateTime value) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(value);
	}
}
