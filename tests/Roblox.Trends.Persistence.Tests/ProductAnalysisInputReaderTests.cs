using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ProductAnalysisInputReaderTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ProductReadCapturesOfficialAgeReviewedOriginsPreviousYoutubeAndTheirMinimumExpiry()
	{
		DateTime now = new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
		DateTime persisted = now.AddDays(-1);
		var clock = new FixedClock(now);
		await using var db = fixture.CreateContext(clock);
		db.Games.Add(new GameRow { UniverseId = 1, Name = "Fixture", DeveloperName = "Same display name",
			CreatedAtUtc = now.AddDays(-90), FirstSeenAtUtc = persisted, PersistedAtUtc = persisted, ExpiresAtUtc = now.AddDays(20) });
		Guid contentId = Guid.NewGuid();
		db.ExternalEntities.Add(new ExternalEntityRow { Id = contentId, SourceId = "youtube", ExternalEntityId = "video",
			EntityKind = "video", Title = "Fixture video", PublishedAtUtc = now.AddDays(-20), ChannelId = "channel",
			MetadataObservedAtUtc = now, MetadataProvenance = "fixture", MetadataQuality = "observed",
			Description = "Retained description", Tags = ["Roblox"], DurationSeconds = 90,
			ContentMetadataObservedAtUtc = now, ContentMetadataProvenance = "fixture-content",
			PersistedAtUtc = persisted, ExpiresAtUtc = now.AddDays(20) });
		ClassificationRow[] labels =
		[
			Label("game", "1", "mechanic", "simulator", now, persisted),
			Label("game", "1", "theme", "forest", now, persisted),
			Label("game", "1", "social_format", "cooperative", now, persisted),
			Label("game", "1", "owner_group", "owner_one", now, persisted),
			Label("game", "1", "origin_group", "roblox_facts", now, persisted),
			Label("external_entity", contentId.ToString("D"), "game_link", "1", now, persisted),
			Label("external_entity", contentId.ToString("D"), "origin_group", "independent_creator", now, persisted)
		];
		ClassificationRow externalOrigin = labels[^1];
		externalOrigin.ExpiresAtUtc = now.AddMinutes(5);
		db.Classifications.AddRange(labels);
		for (int days = 0; days <= 14; days += 7)
		{
			DateTime at = now.AddDays(-days);
			db.ExternalObservations.Add(new ExternalObservationRow { Id = Guid.NewGuid(), EntityId = contentId,
				SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = new string('a', 64), SourceId = "youtube",
				ExternalEntityId = "video", EntityKind = "video", MetricKey = "views", Value = 2000 - days * 100,
				UnitScale = "count", WindowStartUtc = at, WindowEndUtc = at, ObservedAtUtc = at, CollectedAtUtc = at,
				DataQuality = "observed", Provenance = "fixture", AdapterVersion = "youtube-v1",
				PersistedAtUtc = persisted, ExpiresAtUtc = now.AddDays(20) });
		}
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var request = new AnalysisJobRequestDto("7d", ["roblox", "youtube"], [], [], new AnalysisFilterDto([], null, null), "normal");

		AnalysisInput input = await new PostgresAnalysisInputReader(db, clock).ReadAsync(request, default);

		Assert.Equal(now.AddDays(-90), input.GameCreatedAtUtc![1]);
		Assert.Equal(persisted, input.GamePersistedAtUtc![1]);
		Assert.Equal(7, input.Classifications!.Count);
		Assert.Contains(input.Classifications, label => label.Id == externalOrigin.Id);
		Assert.Equal(now.AddMinutes(5), input.EarliestExpiryUtc);
		Assert.Contains(input.ExternalObservations!, point => point.ObservedAtUtc == now.AddDays(-14));
		ExternalContentDto content = Assert.Single(input.ExternalContent!);
		Assert.Equal("Retained description", content.Description);
		Assert.Equal(["Roblox"], Assert.IsType<string[]>(content.Tags));
		Assert.Equal(90, content.DurationSeconds);
		await db.Classifications.IgnoreQueryFilters().Where(label => label.Id == externalOrigin.Id)
			.ExecuteUpdateAsync(update => update.SetProperty(label => label.ExpiresAtUtc, now));
		AnalysisInput expired = await new PostgresAnalysisInputReader(db, clock).ReadAsync(request, default);
		Assert.DoesNotContain(expired.Classifications!, label => label.Id == externalOrigin.Id);
		Assert.True(expired.EarliestExpiryUtc > input.EarliestExpiryUtc);
	}

	private static ClassificationRow Label(string kind, string id, string type, string value, DateTime now, DateTime parent) => new()
	{
		Id = Guid.NewGuid(), TargetKind = kind, TargetId = id, LabelType = type, LabelValue = value,
		Confidence = "high", Source = "manual", Status = "accepted", EvidenceCurrent = true,
		EvidenceJson = JsonSerializer.Serialize(new ClassificationEvidenceDto("manual_review", "v7-pilot", "Fixture", "Fixture", parent,
			EvidenceField: "metadata_context", EvidenceText: new string('b', 64), EvidenceObservedAtUtc: now), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
		ReviewedBy = "reviewer", ReviewedAtUtc = now, ReviewNote = "Reader fixture",
		PersistedAtUtc = now.AddHours(-1), ExpiresAtUtc = now.AddDays(10)
	};

	private sealed class FixedClock(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}
}
