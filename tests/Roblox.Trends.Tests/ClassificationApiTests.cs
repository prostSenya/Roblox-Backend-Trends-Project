using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ClassificationApiTests(DevelopmentApiFactory factory) : IClassFixture<DevelopmentApiFactory>
{
	[Theory]
	[InlineData("/api/v1/content")]
	[InlineData("/api/v1/classifications/suggestions")]
	public async Task UnconfiguredReadsDoNotPretendToReturnEmptyData(string path)
	{
		using var client = factory.CreateClient();
		using HttpResponseMessage response = await client.GetAsync(path);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
	}

	[Theory]
	[InlineData("/api/v1/content?page=0")]
	[InlineData("/api/v1/content?pageSize=101")]
	[InlineData("/api/v1/content?sourceId=unknown")]
	[InlineData("/api/v1/classifications/suggestions?status=verified")]
	[InlineData("/api/v1/classifications/suggestions?targetId=1")]
	[InlineData("/api/v1/classifications/suggestions?targetKind=game&targetId=01")]
	[InlineData("/api/v1/classifications/suggestions?targetKind=external_entity&targetId=bad")]
	public async Task InvalidReadFiltersFailBeforeCallingStorage(string path)
	{
		using var client = factory.CreateClient();
		Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(path)).StatusCode);
	}

	[Fact]
	public async Task ValidBoundedWritesRequirePersistentStorage()
	{
		using var client = factory.CreateClient();
		var generate = new ClassificationGenerateRequestDto([1], [], []);
		var proposal = new ClassificationProposalRequestDto("game", "1", "mechanic", "tycoon", "researcher supplied label");
		var review = new ClassificationReviewRequestDto("accept", "suggested", "Researcher");
		Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/v1/classifications/suggestions", generate)).StatusCode);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/v1/classifications/proposals", proposal)).StatusCode);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync($"/api/v1/classifications/{Guid.NewGuid()}/review", review)).StatusCode);
	}

	[Theory]
	[InlineData("empty")]
	[InlineData("null")]
	[InlineData("too_many")]
	[InlineData("bad_phrase")]
	[InlineData("bad_type")]
	public async Task InvalidGenerationIsRejectedBeforeStorage(string invalid)
	{
		var request = invalid switch
		{
			"empty" => new ClassificationGenerateRequestDto([], [], []),
			"null" => new ClassificationGenerateRequestDto([1], null!, []),
			"too_many" => new ClassificationGenerateRequestDto(Enumerable.Range(1, 101).Select(id => (long)id).ToArray(), [], []),
			"bad_phrase" => new ClassificationGenerateRequestDto([1], [], [new("mechanic", "tycoon", ["!!!"])]),
			_ => new ClassificationGenerateRequestDto([1], [], [new("genre", "tycoon", ["tycoon"])])
		};
		using var client = factory.CreateClient();
		Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/classifications/suggestions", request)).StatusCode);
	}

	[Theory]
	[InlineData("game", "01", "mechanic", "tycoon", "reason")]
	[InlineData("game", "1", "game_link", "2", "reason")]
	[InlineData("external_entity", "not-a-guid", "theme", "anime", "reason")]
	[InlineData("external_entity", "AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA", "theme", "anime", "reason")]
	[InlineData("game", "1", "theme", "anime", "")]
	[InlineData("game", "1", "theme", "anime", "line\nbreak")]
	public async Task InvalidProposalsAreRejected(string kind, string id, string type, string value, string reason)
	{
		using var client = factory.CreateClient();
		var request = new ClassificationProposalRequestDto(kind, id, type, value, reason);
		Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/classifications/proposals", request)).StatusCode);
	}

	[Theory]
	[InlineData("approve", "suggested", "Researcher")]
	[InlineData("accept", "pending", "Researcher")]
	[InlineData("accept", "suggested", " ")]
	public async Task InvalidReviewIsRejected(string decision, string expected, string reviewer)
	{
		using var client = factory.CreateClient();
		Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/classifications/{Guid.NewGuid()}/review",
			new ClassificationReviewRequestDto(decision, expected, reviewer))).StatusCode);
	}

	[Theory]
	[InlineData(true, HttpStatusCode.Conflict)]
	[InlineData(false, HttpStatusCode.BadRequest)]
	public async Task BackendReviewConflictsAndInvalidRequestsHaveSafeHttpStatuses(bool conflict, HttpStatusCode status)
	{
		using var configured = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
		{
			services.RemoveAll<IContentClassification>();
			services.AddSingleton<IContentClassification>(new ConflictClassification(conflict));
		}));
		using var client = configured.CreateClient();
		using HttpResponseMessage response = await client.PostAsJsonAsync($"/api/v1/classifications/{Guid.NewGuid()}/review",
			new ClassificationReviewRequestDto("accept", "suggested", "Researcher"));
		Assert.Equal(status, response.StatusCode);
		Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
		using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		Assert.Equal((int)status, document.RootElement.GetProperty("status").GetInt32());
	}

	[Fact]
	public async Task OpenApiExposesTheReviewWorkflow()
	{
		using var client = factory.CreateClient();
		using JsonDocument document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
		JsonElement paths = document.RootElement.GetProperty("paths");
		Assert.True(paths.GetProperty("/api/v1/classifications/suggestions").TryGetProperty("post", out _));
		Assert.True(paths.GetProperty("/api/v1/classifications/proposals").TryGetProperty("post", out _));
		Assert.True(paths.GetProperty("/api/v1/classifications/{id}/review").TryGetProperty("post", out _));
	}

	private sealed class ConflictClassification(bool conflict) : IContentClassification
	{
		public Task<BackendResult<ClassificationSuggestionDto>> ReviewAsync(Guid id, ClassificationReviewRequestDto request, CancellationToken cancellationToken) =>
			Task.FromResult(conflict ? BackendResult<ClassificationSuggestionDto>.Conflict("classification_review_conflict")
				: BackendResult<ClassificationSuggestionDto>.Invalid("classification_request_invalid"));
		public Task<BackendResult<ClassificationBatchDto>> GenerateAsync(ClassificationGenerateRequestDto request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<BackendResult<ClassificationSuggestionDto>> ProposeAsync(ClassificationProposalRequestDto request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<BackendResult<PagedResult<ClassificationSuggestionDto>>> ListAsync(ClassificationSuggestionQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<BackendResult<PagedResult<ExternalContentDto>>> ReadContentAsync(PageQuery pagination, string? sourceId, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
