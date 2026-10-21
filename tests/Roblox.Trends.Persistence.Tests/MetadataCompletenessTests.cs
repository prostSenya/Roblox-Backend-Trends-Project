using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class MetadataCompletenessTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task OfficialMetadataIsReadThroughApiModelAndNeverRenewsRetentionOrAcceptsOlderConflict()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresObservationStore(db);
		GameMetadata metadata = Game(Now().AddMinutes(-5));
		await store.SaveAsync(metadata, [], default);
		GameRow first = await db.Games.AsNoTracking().SingleAsync();
		await store.SaveAsync(metadata, [], default);
		await store.SaveAsync(metadata with { Name = "Old response", MetadataObservedAtUtc = metadata.MetadataObservedAtUtc!.Value.AddMinutes(-1) }, [], default);
		GameDetailsDto details = (await new PostgresTrendCatalog(db).GetGameAsync(new UniverseId(1), default)).Value!;
		Assert.Equal("Game", details.Game.Name);
		Assert.Equal(metadata.CreatedAtUtc, details.Metadata!.CreatedAtUtc);
		Assert.Equal(metadata.UpdatedAtUtc, details.Metadata.UpdatedAtUtc);
		Assert.Equal("Group", details.Metadata.CreatorType);
		Assert.Equal(7, details.Metadata.CreatorId);
		Assert.Equal("https://www.roblox.com/games/11", details.Metadata.GameUrl);
		Assert.Equal("https://tr.rbxcdn.com/a.png", details.Metadata.IconUrl);
		Assert.Equal(metadata.IconObservedAtUtc, details.Metadata.IconObservedAtUtc);
		Assert.Equal(metadata.IconProvenance, details.Metadata.IconProvenance);
		GameRow actual = await db.Games.AsNoTracking().SingleAsync();
		Assert.Equal(first.PersistedAtUtc, actual.PersistedAtUtc);
		Assert.Equal(first.ExpiresAtUtc, actual.ExpiresAtUtc);
		InvalidOperationException conflict = await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(metadata with { CreatorId = 8 }, [], default));
		Assert.Equal("game_metadata_identity_conflict", conflict.Message);
		Assert.Equal(7, (await db.Games.AsNoTracking().SingleAsync()).CreatorId);
	}

	[Fact]
	public async Task FullVideoDetailsKeepOwnClockAcrossNewerSearchMetadataAndConflictRollback()
	{
		await using var db = fixture.CreateContext();
		DateTime observed = Now().AddMinutes(-5);
		SourceEntity full = new("AbCdEfGhI_1", "video", "Video", "https://www.youtube.com/watch?v=AbCdEfGhI_1",
			ChannelId: "UC_channel", MetadataObservedAtUtc: observed, MetadataProvenance: "fixture://videos",
			Description: "Full description", Tags: [], DurationSeconds: 0, MetadataQuality: "observed",
			ContentMetadataObservedAtUtc: observed, ContentMetadataProvenance: "fixture://videos#snippet,contentDetails");
		await SaveVideoAsync(db, full);
		ExternalEntityRow first = await db.ExternalEntities.AsNoTracking().SingleAsync();
		await SaveVideoAsync(db, full with { MetadataObservedAtUtc = observed.AddMinutes(1), MetadataProvenance = "fixture://search",
			Description = null, Tags = null, DurationSeconds = null, ContentMetadataObservedAtUtc = null, ContentMetadataProvenance = null });
		ExternalContentDto content = Assert.Single((await new PostgresContentClassification(db).ReadContentAsync(new(), "youtube", default)).Value!.Items);
		Assert.Equal("Full description", content.Description);
		Assert.Empty(content.Tags!);
		Assert.Equal(0, content.DurationSeconds);
		Assert.Equal(observed, content.ContentMetadataObservedAtUtc);
		Assert.Equal(observed.AddMinutes(1), content.MetadataObservedAtUtc);
		Assert.Equal(first.ExpiresAtUtc, content.ExpiresAtUtc);
		await SaveVideoAsync(db, full with { ContentMetadataObservedAtUtc = observed.AddMinutes(2), DurationSeconds = 42 });
		JobExecutionException conflict = await Assert.ThrowsAsync<JobExecutionException>(() => SaveVideoAsync(db,
			full with { ContentMetadataObservedAtUtc = observed.AddMinutes(2), DurationSeconds = 99 }));
		Assert.Equal("external_content_metadata_identity_conflict", conflict.Code);
		Assert.Equal(42, (await db.ExternalEntities.AsNoTracking().SingleAsync()).DurationSeconds);
	}

	[Fact]
	public async Task ReviewedIdentityAndSocialLabelsStayManualAndBecomeStaleAfterMetadataChanges()
	{
		await using var db = fixture.CreateContext();
		GameMetadata metadata = Game(Now().AddMinutes(-5));
		await new PostgresObservationStore(db).SaveAsync(metadata, [], default);
		var service = new PostgresContentClassification(db);
		foreach ((string type, string value) in new[] { ("owner_group", "verified-owner-a"), ("origin_group", "verified-origin-a"), ("social_format", "cooperative") })
		{
			ClassificationSuggestionDto proposed = (await service.ProposeAsync(new("game", "1", type, value, "Reviewed source evidence"), default)).Value!;
			Assert.Equal("suggested", proposed.Status);
			Assert.Equal("metadata_context", proposed.Evidence!.EvidenceField);
			Assert.NotNull(proposed.Evidence.EvidenceText);
			Assert.DoesNotContain((await new PostgresTrendCatalog(db).GetGameAsync(new UniverseId(1), default)).Value!.Classifications,
				row => row.LabelType == type);
			Assert.Equal("accepted", (await service.ReviewAsync(proposed.Id, new("accept", "suggested", "Reviewer"), default)).Value!.Status);
			Assert.Equal(BackendResultKind.Conflict, (await service.ReviewAsync(proposed.Id, new("reject", "suggested", "Other reviewer"), default)).Kind);
		}
		Assert.Equal(3, (await new PostgresTrendCatalog(db).GetGameAsync(new UniverseId(1), default)).Value!.Classifications.Length);
		await new PostgresObservationStore(db).SaveAsync(metadata with { CreatorId = 8, MetadataObservedAtUtc = metadata.MetadataObservedAtUtc!.Value.AddMinutes(1) }, [], default);
		Assert.Empty((await new PostgresTrendCatalog(db).GetGameAsync(new UniverseId(1), default)).Value!.Classifications);
		Assert.All(await db.Classifications.AsNoTracking().ToArrayAsync(), row => { Assert.Equal("accepted", row.Status); Assert.False(row.EvidenceCurrent); });
	}

	[Fact]
	public async Task AnomalyApprovalIsBoundToRetainedSamplePairAndCannotApproveTheNextWindow()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresObservationStore(db);
		DateTime end = Now().AddMinutes(-5);
		DateTime start = end.AddDays(-7);
		await store.SaveAsync(Game(end), [Point(start, 1000), Point(end, 100000)], default);
		var service = new PostgresContentClassification(db);
		var request = new ClassificationProposalRequestDto("game", "1", "anomaly_review", "confirmed_change", "Compared both raw counters",
			"visits_velocity_change", end, start);
		Assert.Equal(BackendResultKind.Invalid, (await service.ProposeAsync(request with { EvidenceWindowStartUtc = start.AddSeconds(-1) }, default)).Kind);
		ClassificationSuggestionDto proposed = (await service.ProposeAsync(request, default)).Value!;
		Assert.Equal(start, proposed.Evidence!.EvidenceWindowStartUtc);
		Assert.Equal(end, proposed.Evidence.EvidenceObservedAtUtc);
		Assert.Equal("accepted", (await service.ReviewAsync(proposed.Id, new("accept", "suggested", "Reviewer"), default)).Value!.Status);
		await store.SaveAsync(null, [Point(end.AddMinutes(1), 100001)], default);
		Assert.Equal(BackendResultKind.Conflict, (await service.ReviewAsync(proposed.Id, new("accept", "accepted", "Reviewer"), default)).Kind);
	}

	[Theory]
	[InlineData("other_source")]
	[InlineData("fractional_counter")]
	public async Task AnomalyScopeCannotApproveForeignOrFractionalCounters(string invalid)
	{
		await using var db = fixture.CreateContext();
		DateTime end = Now().AddMinutes(-5);
		DateTime start = end.AddDays(-7);
		ObservationDto[] points = [Point(start, 1000), Point(end, 100000)];
		points = points.Select(point => invalid == "other_source" ? point with { SourceId = "other" }
			: point with { Value = point.Value + 0.5m }).ToArray();
		await new PostgresObservationStore(db).SaveAsync(Game(end), points, default);
		var request = new ClassificationProposalRequestDto("game", "1", "anomaly_review", "confirmed_change", "Compared counters",
			"visits_velocity_change", end, start);
		Assert.Equal(BackendResultKind.Invalid, (await new PostgresContentClassification(db).ProposeAsync(request, default)).Kind);
	}

	private static DateTime Now() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
	private static GameMetadata Game(DateTime observed) => new(1, 11, "Game", "Display name", observed.AddYears(-1), "Description", observed,
		observed.AddDays(-1), "https://www.roblox.com/games/11", 7, "Group", observed, "fixture://official-games", "observed",
		"https://tr.rbxcdn.com/a.png", observed, "fixture://official-icons");
	private static ObservationDto Point(DateTime observed, decimal value) => new("roblox", "1", "game", "visits", value, "count",
		observed, observed, observed, Now(), null, null, "observed", "fixture://counter", "fixture-v1");
	private static async Task SaveVideoAsync(TrendsDbContext db, SourceEntity entity)
	{
		var queue = new PostgresJobQueue(db);
		await new ExternalCollectionJobs(queue, new PostgresJobReader(db)).CreateAsync("youtube", new([entity.ExternalEntityId], null), default);
		JobLease lease = (await queue.ClaimAsync(["source_collection"], "youtube", "metadata-completeness", TimeSpan.FromMinutes(2), default))!;
		Assert.True(await new PostgresExternalCollectionStore(db).SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, "youtube", [entity], [], default));
	}
}
