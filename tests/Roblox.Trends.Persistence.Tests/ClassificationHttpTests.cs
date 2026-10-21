using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ClassificationHttpTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ReviewWorkflowPublishesRelatedVideoAndLabelsButKeepsTheOldSnapshotImmutable()
	{
		Guid videoId = Guid.NewGuid();
		await using (var db = fixture.CreateContext())
		{
			db.Games.Add(new GameRow { UniverseId = 1, Name = "Fruit Tycoon", DeveloperName = "Fixture creator", FirstSeenAtUtc = DateTime.UtcNow });
			db.ExternalEntities.Add(new ExternalEntityRow
			{
				Id = videoId, SourceId = "youtube", ExternalEntityId = "abcDef12345", EntityKind = "video",
				Title = "Fruit Tycoon walkthrough", Url = "https://www.youtube.com/watch?v=abcDef12345"
			});
			await db.SaveChangesAsync();
		}
		await using var factory = new ConfiguredApiFactory(fixture.ConnectionString);
		using var client = factory.CreateClient();
		PagedResult<ExternalContentDto>? content = await client.GetFromJsonAsync<PagedResult<ExternalContentDto>>("/api/v1/content?sourceId=youtube");
		Assert.Equal(videoId, Assert.Single(content!.Items).Id);

		var request = new ClassificationGenerateRequestDto([1], [videoId], [new("mechanic", "tycoon", ["tycoon"])]);
		using HttpResponseMessage generatedResponse = await client.PostAsJsonAsync("/api/v1/classifications/suggestions", request);
		Assert.Equal(HttpStatusCode.OK, generatedResponse.StatusCode);
		ClassificationBatchDto batch = (await generatedResponse.Content.ReadFromJsonAsync<ClassificationBatchDto>())!;
		Assert.Equal(3, batch.Items.Count);
		Assert.All(batch.Items, item => Assert.Equal("suggested", item.Status));
		GameDetailsDto before = (await client.GetFromJsonAsync<GameDetailsDto>("/api/v1/games/1"))!;
		Assert.Empty(before.RelatedVideos);
		Assert.Null(before.Game.MainMechanic);

		ClassificationSuggestionDto link = batch.Items.Single(item => item.LabelType == "game_link");
		ClassificationSuggestionDto label = batch.Items.Single(item => item.TargetKind == "game");
		foreach (ClassificationSuggestionDto item in new[] { link, label })
		{
			using HttpResponseMessage accepted = await client.PostAsJsonAsync($"/api/v1/classifications/{item.Id}/review",
				new ClassificationReviewRequestDto("accept", "suggested", "Fixture researcher", "Inspected fixture evidence"));
			Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
			Assert.Equal("accepted", (await accepted.Content.ReadFromJsonAsync<ClassificationSuggestionDto>())!.Status);
		}
		GameDetailsDto after = (await client.GetFromJsonAsync<GameDetailsDto>("/api/v1/games/1"))!;
		Assert.Equal("tycoon", after.Game.MainMechanic);
		RelatedVideoDto related = Assert.Single(after.RelatedVideos);
		Assert.Equal("abcDef12345", related.ExternalEntityId);
		Assert.Equal(link.Id, related.ClassificationId);
		Assert.Equal("title-phrases-v1", related.Evidence!.RuleVersion);
		PagedResult<MechanicRowDto> mechanics = (await client.GetFromJsonAsync<PagedResult<MechanicRowDto>>("/api/v1/mechanics"))!;
		Assert.Equal("tycoon", Assert.Single(mechanics.Items).Mechanic);

		using HttpResponseMessage analysisResponse = await client.PostAsJsonAsync("/api/v1/analysis/jobs",
			new AnalysisJobRequestDto("7d", ["roblox"], [], [], new([1], null, null), "normal"));
		Assert.Equal(HttpStatusCode.Accepted, analysisResponse.StatusCode);
		Guid jobId = (await analysisResponse.Content.ReadFromJsonAsync<JobAcceptedDto>())!.JobId;
		await using (var scope = factory.Services.CreateAsyncScope())
		{
			var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
			JobLease lease = (await queue.ClaimAsync(["analysis"], null, "classification-http-fixture", TimeSpan.FromMinutes(2), default))!;
			Assert.Equal(jobId, lease.JobId);
			Assert.True(await scope.ServiceProvider.GetRequiredService<AnalysisJobHandler>().ExecuteAsync(lease, default));
		}
		AnalysisSnapshotDto snapshot = (await client.GetFromJsonAsync<AnalysisSnapshotDto>($"/api/v1/snapshots/{jobId}"))!;
		Assert.Equal("tycoon", Assert.Single(snapshot.Games).MainMechanic);
		Assert.Contains(snapshot.Explanation!.Classifications!, item => item.Id == link.Id && item.ReviewedBy == "Fixture researcher");
		Assert.DoesNotContain("external_signals_not_linked_to_games", snapshot.Explanation.Limitations);
		Assert.Contains("search_uses_explicit_import_context", snapshot.Explanation.Limitations);
		Assert.Contains(snapshot.Explanation.Classifications!, item => item.Id == label.Id && item.Evidence!.RuleVersion == "title-phrases-v1");

		using HttpResponseMessage rejected = await client.PostAsJsonAsync($"/api/v1/classifications/{link.Id}/review",
			new ClassificationReviewRequestDto("reject", "accepted", "Second researcher", "Correction"));
		Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
		Assert.Empty((await client.GetFromJsonAsync<GameDetailsDto>("/api/v1/games/1"))!.RelatedVideos);
		AnalysisSnapshotDto old = (await client.GetFromJsonAsync<AnalysisSnapshotDto>($"/api/v1/snapshots/{jobId}"))!;
		Assert.Contains(old.Explanation!.Classifications!, item => item.Id == link.Id && item.Status == "accepted");
		using HttpResponseMessage staleReview = await client.PostAsJsonAsync($"/api/v1/classifications/{link.Id}/review",
			new ClassificationReviewRequestDto("accept", "suggested", "Old request"));
		Assert.Equal(HttpStatusCode.Conflict, staleReview.StatusCode);

		PagedResult<ClassificationSuggestionDto> rejectedItems = (await client.GetFromJsonAsync<PagedResult<ClassificationSuggestionDto>>(
			"/api/v1/classifications/suggestions?status=rejected"))!;
		Assert.Equal(link.Id, Assert.Single(rejectedItems.Items).Id);
	}

	[Fact]
	public async Task UnknownTargetsAndStaleEvidenceReturnSafe404And409()
	{
		await using var factory = new ConfiguredApiFactory(fixture.ConnectionString);
		using var client = factory.CreateClient();
		var proposal = new ClassificationProposalRequestDto("game", "1", "theme", "city", "Manual fixture proposal");
		Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/v1/classifications/proposals", proposal)).StatusCode);
		await using (var db = fixture.CreateContext())
		{
			db.Games.Add(new GameRow { UniverseId = 1, Name = "City Builder", DeveloperName = "Fixture", FirstSeenAtUtc = DateTime.UtcNow });
			await db.SaveChangesAsync();
		}
		using HttpResponseMessage created = await client.PostAsJsonAsync("/api/v1/classifications/proposals", proposal);
		Assert.Equal(HttpStatusCode.OK, created.StatusCode);
		ClassificationSuggestionDto item = (await created.Content.ReadFromJsonAsync<ClassificationSuggestionDto>())!;
		await using (var db = fixture.CreateContext())
		{
			GameRow game = (await db.Games.FindAsync(1L))!;
			game.Name = "Different game title";
			await db.SaveChangesAsync();
		}
		using HttpResponseMessage reviewed = await client.PostAsJsonAsync($"/api/v1/classifications/{item.Id}/review",
			new ClassificationReviewRequestDto("accept", "suggested", "Fixture"));
		Assert.Equal(HttpStatusCode.Conflict, reviewed.StatusCode);
		Assert.Contains("classification_evidence_changed", await reviewed.Content.ReadAsStringAsync());
		Assert.DoesNotContain("UPDATE", await reviewed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
	}

	private sealed class ConfiguredApiFactory(string connection) : WebApplicationFactory<Program>
	{
		protected override void ConfigureWebHost(IWebHostBuilder builder)
		{
			builder.UseEnvironment("Development");
			builder.UseSetting("RobloxTrends:LocalDesktop", "true");
			builder.UseSetting("RemoteAccess:AuthEnabled", "false");
			builder.UseSetting("ConnectionStrings:Trends", connection);
			builder.UseSetting("ConnectionStrings:Redis", string.Empty);
			builder.ConfigureLogging(logging => logging.ClearProviders());
		}
	}
}
