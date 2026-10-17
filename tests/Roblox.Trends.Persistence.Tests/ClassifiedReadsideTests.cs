using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ClassifiedReadsideTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Theory]
	[InlineData("suggested")]
	[InlineData("rejected")]
	public async Task UnacceptedLabelsAreInvisibleToCatalogFiltersRankingsAndAnalysis(string status)
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		db.Classifications.AddRange(Label(1, "mechanic", "simulator", now, status), Label(1, "theme", "city", now, status));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var catalog = new PostgresTrendCatalog(db);

		Assert.Empty((await catalog.GetGamesAsync(Query("simulator"), default)).Value!.Items);
		Assert.Empty((await catalog.GetGamesAsync(Query(theme: "city"), default)).Value!.Items);
		GameDetailsDto details = (await catalog.GetGameAsync(new UniverseId(1), default)).Value!;
		Assert.Null(details.Game.MainMechanic);
		Assert.Null(details.Game.Theme);
		Assert.Empty(details.Classifications);
		Assert.Empty((await catalog.GetMechanicsAsync(new PageQuery(1, 25), default)).Value!.Items);
		Assert.Empty((await catalog.GetThemesAsync(new PageQuery(1, 25), default)).Value!.Items);
		var reader = new PostgresAnalysisInputReader(db, clock);
		Assert.Empty((await reader.ReadAsync(Request("simulator"), default)).Games);
		Assert.Empty((await reader.ReadAsync(Request(theme: "city"), default)).Games);
		AnalysisInput unfiltered = await reader.ReadAsync(Request(), default);
		Assert.Null(Assert.Single(unfiltered.Games).MainMechanic);
		Assert.Empty(unfiltered.Classifications!);
	}

	[Fact]
	public async Task PrimaryLabelsPreferLatestReviewThenStableValueAndLegacyRemainsAccepted()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		ClassificationRow oldReview = Label(1, "mechanic", "zoo", now);
		oldReview.ReviewedAtUtc = now.AddHours(-2);
		ClassificationRow newest = Label(1, "mechanic", "trading", now);
		newest.ReviewedAtUtc = now.AddHours(-1);
		ClassificationRow tie = Label(1, "mechanic", "building", now);
		tie.ReviewedAtUtc = newest.ReviewedAtUtc;
		db.Classifications.AddRange(Label(1, "mechanic", "alpha", now), oldReview, newest, tie,
			Label(1, "theme", "zebra", now), Label(1, "theme", "city", now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var catalog = new PostgresTrendCatalog(db);

		GameListItemDto item = Assert.Single((await catalog.GetGamesAsync(Query(), default)).Value!.Items);
		Assert.Equal("building", item.MainMechanic);
		Assert.Equal("city", item.Theme);
		Assert.Single((await catalog.GetGamesAsync(Query("alpha"), default)).Value!.Items);
		Assert.Equal(6, (await catalog.GetGameAsync(new UniverseId(1), default)).Value!.Classifications.Length);
		Assert.Equal(4, (await catalog.GetMechanicsAsync(new PageQuery(1, 25), default)).Value!.Items.Count);
		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(Request(), default);
		Assert.Equal("building", Assert.Single(input.Games).MainMechanic);
		Assert.Equal("city", input.Games[0].Theme);
		Assert.All(input.Classifications!, classification => Assert.Null(classification.Evidence));
		AnalysisInput filtered = await new PostgresAnalysisInputReader(db, clock).ReadAsync(Request("alpha"), default);
		Assert.Equal("building", Assert.Single(filtered.Games).MainMechanic);
		Assert.Contains(filtered.Classifications!, label => label.LabelValue == "alpha");
	}

	[Fact]
	public async Task RelatedVideosRequireLiveAcceptedLinksAndVideoMetadataWithHttpsUrl()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		ExternalEntityRow good = External("good", now);
		good.Url = "HTTPS://example.test/watch/good";
		ExternalEntityRow suggested = External("suggested", now);
		ExternalEntityRow rejected = External("rejected", now);
		ExternalEntityRow insecure = External("insecure", now);
		insecure.Url = "http://example.test/video";
		ExternalEntityRow missingUrl = External("missing", now);
		missingUrl.Url = null;
		ExternalEntityRow otherKind = External("channel", now);
		otherKind.EntityKind = "channel";
		ExternalEntityRow expiredMetadata = External("expired-metadata", now);
		expiredMetadata.ExpiresAtUtc = now;
		ExternalEntityRow expiredLink = External("expired-link", now);
		db.ExternalEntities.AddRange(good, suggested, rejected, insecure, missingUrl, otherKind, expiredMetadata, expiredLink);
		ClassificationRow accepted = Link(good, now);
		accepted.ReviewedAtUtc = now.AddMinutes(-1);
		accepted.EvidenceJson = JsonSerializer.Serialize(Evidence(good, now), new JsonSerializerOptions(JsonSerializerDefaults.Web));
		ClassificationRow expired = Link(expiredLink, now);
		expired.ExpiresAtUtc = now;
		db.Classifications.AddRange(accepted, Link(good, now), Link(suggested, now, "suggested"), Link(rejected, now, "rejected"),
			Link(insecure, now), Link(missingUrl, now), Link(otherKind, now), Link(expiredMetadata, now), expired);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		RelatedVideoDto video = Assert.Single((await new PostgresTrendCatalog(db).GetGameAsync(new UniverseId(1), default)).Value!.RelatedVideos);

		Assert.Equal(good.ExternalEntityId, video.ExternalEntityId);
		Assert.Equal(accepted.Id, video.ClassificationId);
		Assert.Equal("title_exact", video.Evidence!.RuleId);
	}

	[Fact]
	public async Task DuplicateLinksDoNotConsumeTheRelatedVideoLimit()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext(new FixedTimeProvider(now));
		db.Games.Add(Game(1, now));
		ExternalEntityRow first = External("000", now);
		ExternalEntityRow second = External("001", now);
		db.ExternalEntities.AddRange(first, second);
		db.Classifications.AddRange(Enumerable.Range(0, 110).Select(_ => Link(first, now)));
		db.Classifications.Add(Link(second, now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		RelatedVideoDto[] videos = (await new PostgresTrendCatalog(db).GetGameAsync(new UniverseId(1), default)).Value!.RelatedVideos;

		Assert.Equal(new[] { "000", "001" }, videos.Select(video => video.ExternalEntityId));
	}

	[Fact]
	public async Task SnapshotPersistsReviewedClassificationAndLinkEvidenceWithSourceLimitedExpiry()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		ExternalEntityRow video = External("video", now);
		video.ExpiresAtUtc = now.AddMinutes(20);
		db.ExternalEntities.Add(video);
		ClassificationRow mechanic = Label(1, "mechanic", "building", now);
		mechanic.ReviewedAtUtc = now.AddMinutes(-5);
		mechanic.ReviewedBy = "reviewer";
		mechanic.ReviewNote = "Verified game description.";
		mechanic.EvidenceJson = JsonSerializer.Serialize(new ClassificationEvidenceDto("mechanic_rule", "rules-v1", "build", "Game 1", now.AddDays(-1)));
		ClassificationRow link = Link(video, now);
		link.EvidenceJson = JsonSerializer.Serialize(Evidence(video, now));
		db.Classifications.AddRange(mechanic, link, Label(1, "theme", "city", now, "suggested"));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var queue = new PostgresJobQueue(db);
		var snapshots = new PostgresSnapshotStore(db);
		var jobs = new PostgresAnalysisJobs(queue, new PostgresJobReader(db), snapshots);
		Guid jobId = (await jobs.CreateAsync(Request(), default)).Value!.JobId;
		JobLease lease = (await queue.ClaimAsync(["analysis"], null, "classification-test", TimeSpan.FromMinutes(5), default))!;
		var handler = new AnalysisJobHandler(new PostgresAnalysisInputReader(db, clock), snapshots, clock);

		Assert.True(await handler.ExecuteAsync(lease, default));
		db.ChangeTracker.Clear();
		AnalysisSnapshotDto snapshot = (await snapshots.ReadAsync(jobId, default))!;
		ClassificationSuggestionDto[] evidence = snapshot.Explanation!.Classifications!.ToArray();
		Assert.Equal(2, evidence.Length);
		ClassificationSuggestionDto persistedMechanic = Assert.Single(evidence, item => item.Id == mechanic.Id);
		Assert.Equal(mechanic.ReviewedAtUtc, persistedMechanic.ReviewedAtUtc);
		Assert.Equal(mechanic.ReviewedBy, persistedMechanic.ReviewedBy);
		Assert.Equal(mechanic.ReviewNote, persistedMechanic.ReviewNote);
		Assert.Equal("mechanic_rule", persistedMechanic.Evidence!.RuleId);
		Assert.Equal("title_exact", Assert.Single(evidence, item => item.Id == link.Id).Evidence!.RuleId);
		AnalysisSnapshotRow row = await db.AnalysisSnapshots.SingleAsync();
		Assert.Equal(video.ExpiresAtUtc, row.ExpiresAtUtc);
		using JsonDocument inputs = JsonDocument.Parse(row.InputsJson);
		Assert.Equal(2, inputs.RootElement.GetProperty("input").GetProperty("classifications").GetArrayLength());
		Assert.Null(Assert.Single(snapshot.Games).PopularityScore);
	}

	[Fact]
	public async Task ReaderOmitsLinksWithExpiredParentsAndUnacceptedLinks()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		ExternalEntityRow expired = External("expired", now);
		expired.ExpiresAtUtc = now;
		ExternalEntityRow unaccepted = External("suggested", now);
		db.ExternalEntities.AddRange(expired, unaccepted);
		db.Classifications.AddRange(Link(expired, now), Link(unaccepted, now, "suggested"), Label(1, "theme", "city", now));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(Request(), default);

		Assert.Equal("theme", Assert.Single(input.Classifications!).LabelType);
		Assert.Equal(now.AddDays(2), input.EarliestExpiryUtc);
	}

	[Fact]
	public async Task ReaderExcludesReviewsAfterCaptureFromPrimaryFiltersProvenanceAndExpiry()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		ClassificationRow legacy = Label(1, "mechanic", "alpha", now);
		ClassificationRow past = Label(1, "mechanic", "building", now);
		past.ReviewedAtUtc = now.AddMinutes(-1);
		ClassificationRow future = Label(1, "mechanic", "simulator", now);
		future.ReviewedAtUtc = now.AddMinutes(1);
		future.ExpiresAtUtc = now.AddSeconds(15);
		ExternalEntityRow pastVideo = External("past-video", now);
		ExternalEntityRow futureVideo = External("future-video", now);
		futureVideo.ExpiresAtUtc = now.AddSeconds(20);
		db.ExternalEntities.AddRange(pastVideo, futureVideo);
		ClassificationRow pastLink = Link(pastVideo, now);
		pastLink.ReviewedAtUtc = now.AddMinutes(-1);
		ClassificationRow futureLink = Link(futureVideo, now);
		futureLink.ReviewedAtUtc = now.AddMinutes(1);
		futureLink.ExpiresAtUtc = now.AddSeconds(10);
		db.Classifications.AddRange(legacy, past, future, pastLink, futureLink);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var reader = new PostgresAnalysisInputReader(db, clock);

		AnalysisInput input = await reader.ReadAsync(Request(), default);

		Assert.Equal("building", Assert.Single(input.Games).MainMechanic);
		Assert.Equal(3, input.Classifications!.Count);
		Assert.Contains(input.Classifications, classification => classification.Id == legacy.Id);
		Assert.Contains(input.Classifications, classification => classification.Id == past.Id);
		Assert.Contains(input.Classifications, classification => classification.Id == pastLink.Id);
		Assert.DoesNotContain(input.Classifications, classification => classification.Id == future.Id || classification.Id == futureLink.Id);
		Assert.Equal(pastLink.ExpiresAtUtc, input.EarliestExpiryUtc);
		Assert.Empty((await reader.ReadAsync(Request("simulator"), default)).Games);
		Assert.Equal("building", Assert.Single((await reader.ReadAsync(Request("alpha"), default)).Games).MainMechanic);
		Assert.Equal("building", Assert.Single((await reader.ReadAsync(Request("building"), default)).Games).MainMechanic);
	}

	[Fact]
	public async Task ReaderRejectsOversizedClassificationEvidenceInsteadOfSilentlyTruncating()
	{
		DateTime now = UtcNow();
		var clock = new FixedTimeProvider(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(Game(1, now));
		db.Classifications.AddRange(Enumerable.Range(0, PostgresAnalysisInputReader.MaximumClassifications + 1)
			.Select(index => Label(1, "mechanic", $"label-{index}", now)));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
			() => new PostgresAnalysisInputReader(db, clock).ReadAsync(Request(), default));

		Assert.Equal("analysis_classification_capacity_exceeded", error.Message);
	}

	private static DateTime UtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
	private static GameQuery Query(string? mechanic = null, string? theme = null) => new(new PageQuery(1, 25), null, mechanic, theme);
	private static AnalysisJobRequestDto Request(string? mechanic = null, string? theme = null) =>
		new("14d", ["roblox"], [], [], new AnalysisFilterDto([], mechanic, theme), "normal");

	private static GameRow Game(long id, DateTime now) => new()
	{
		UniverseId = id, Name = $"Game {id}", DeveloperName = "Creator", FirstSeenAtUtc = now.AddDays(-1),
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(10)
	};

	private static ClassificationRow Label(long id, string type, string value, DateTime now, string status = "accepted") => new()
	{
		Id = Guid.NewGuid(), TargetKind = "game", TargetId = id.ToString(CultureInfo.InvariantCulture), LabelType = type,
		LabelValue = value, Confidence = "manual", Source = "researcher", Status = status,
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};

	private static ExternalEntityRow External(string id, DateTime now) => new()
	{
		Id = Guid.NewGuid(), SourceId = "youtube", ExternalEntityId = id, EntityKind = "video", Title = "Game 1 gameplay",
		Url = $"https://example.test/watch/{id}", PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(2)
	};

	private static ClassificationRow Link(ExternalEntityRow entity, DateTime now, string status = "accepted") => new()
	{
		Id = Guid.NewGuid(), TargetKind = "external_entity", TargetId = entity.Id.ToString("D"), LabelType = "game_link",
		LabelValue = "1", Confidence = "medium", Source = "rules-v1", Status = status,
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(1)
	};

	private static ClassificationEvidenceDto Evidence(ExternalEntityRow entity, DateTime now) =>
		new("title_exact", "rules-v1", "Game 1", entity.Title, entity.PersistedAtUtc, "Game 1", now.AddDays(-1));

	private sealed class FixedTimeProvider(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now);
	}
}
