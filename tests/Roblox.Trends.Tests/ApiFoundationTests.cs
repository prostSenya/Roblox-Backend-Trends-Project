using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ApiFoundationTests : IClassFixture<DevelopmentApiFactory>, IDisposable
{
	private const string ValidAnalysisRequest = """
		{
			"periodPreset": "7d",
			"sourceIds": ["roblox"],
			"regions": [],
			"languages": [],
			"filters": { "universeIds": [], "mechanic": null, "theme": null },
			"priority": "normal"
		}
		""";

	private readonly HttpClient _client;

	public ApiFoundationTests(DevelopmentApiFactory factory)
	{
		_client = factory.CreateClient(new WebApplicationFactoryClientOptions
		{
			BaseAddress = new Uri("https://localhost"),
			AllowAutoRedirect = false
		});
	}

	[Fact]
	public async Task LivenessReportsThatTheHostIsRunningAsync()
	{
		using HttpResponseMessage response = await _client.GetAsync("/health/live");

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
	}

	[Fact]
	public async Task ReadinessExplainsThatPersistenceIsNotConfiguredAsync()
	{
		using HttpResponseMessage response = await _client.GetAsync("/health/ready");

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		Assert.Equal("persistence_not_configured", document.RootElement.GetProperty("code").GetString());
	}

	[Fact]
	public async Task WeatherForecastTemplateIsRemovedAsync()
	{
		using HttpResponseMessage response = await _client.GetAsync("/weatherforecast");

		Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
	}

	[Theory]
	[InlineData("/api/v1/games")]
	[InlineData("/api/v1/games/1")]
	[InlineData("/api/v1/mechanics")]
	[InlineData("/api/v1/themes")]
	[InlineData("/api/v1/analysis/jobs/11111111-1111-1111-1111-111111111111")]
	[InlineData("/api/v1/snapshots/11111111-1111-1111-1111-111111111111")]
	[InlineData("/api/v1/exports/11111111-1111-1111-1111-111111111111")]
	public async Task ReadsDoNotPretendThatUnconfiguredPersistenceContainsNoDataAsync(string path)
	{
		using HttpResponseMessage response = await _client.GetAsync(path);

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
	}

	[Fact]
	public async Task AnalysisDoesNotAcceptAJobWithoutPersistingItAsync()
	{
		using var content = new StringContent(ValidAnalysisRequest, Encoding.UTF8, "application/json");
		using HttpResponseMessage response = await _client.PostAsync("/api/v1/analysis/jobs", content);

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		Assert.False(document.RootElement.TryGetProperty("jobId", out _));
		Assert.Null(response.Headers.Location);
	}

	[Fact]
	public async Task ExportDoesNotAcceptAJobWithoutPersistingItAsync()
	{
		using HttpResponseMessage response = await _client.PostAsync(
			"/api/v1/reports/11111111-1111-1111-1111-111111111111/exports/google-drive", null);

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		Assert.False(document.RootElement.TryGetProperty("jobId", out _));
		Assert.Null(response.Headers.Location);
	}

	[Theory]
	[InlineData("/api/v1/games?page=0")]
	[InlineData("/api/v1/games?page=-1")]
	[InlineData("/api/v1/games?pageSize=0")]
	[InlineData("/api/v1/games?pageSize=101")]
	[InlineData("/api/v1/games?page=abc")]
	[InlineData("/api/v1/mechanics?page=-1")]
	[InlineData("/api/v1/themes?pageSize=0")]
	[InlineData("/api/v1/games/-1")]
	[InlineData("/api/v1/games/0")]
	[InlineData("/api/v1/analysis/jobs/00000000-0000-0000-0000-000000000000")]
	[InlineData("/api/v1/snapshots/00000000-0000-0000-0000-000000000000")]
	[InlineData("/api/v1/exports/00000000-0000-0000-0000-000000000000")]
	public async Task InvalidReadArgumentsAreRejectedBeforePersistenceAsync(string path)
	{
		using HttpResponseMessage response = await _client.GetAsync(path);

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Fact]
	public async Task EmptyReportIdIsRejectedAsync()
	{
		using HttpResponseMessage response = await _client.PostAsync(
			"/api/v1/reports/00000000-0000-0000-0000-000000000000/exports/google-drive", null);

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Theory]
	[InlineData("sourceIds", "[]")]
	[InlineData("sourceIds", "null")]
	[InlineData("sourceIds", "[null]")]
	[InlineData("sourceIds", "[\"\"]")]
	[InlineData("regions", "null")]
	[InlineData("regions", "[null]")]
	[InlineData("languages", "null")]
	[InlineData("languages", "[null]")]
	[InlineData("filters", "null")]
	[InlineData("filters", "{\"universeIds\":null,\"mechanic\":null,\"theme\":null}")]
	[InlineData("filters", "{\"universeIds\":[0],\"mechanic\":null,\"theme\":null}")]
	[InlineData("filters", "{\"universeIds\":[-1],\"mechanic\":null,\"theme\":null}")]
	[InlineData("periodPreset", "\"\"")]
	[InlineData("priority", "null")]
	public async Task InvalidAnalysisSelectionsAreRejectedBeforePersistenceAsync(string propertyName, string replacementJson)
	{
		JsonObject request = JsonNode.Parse(ValidAnalysisRequest)!.AsObject();
		request[propertyName] = JsonNode.Parse(replacementJson);
		using var content = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json");
		using HttpResponseMessage response = await _client.PostAsync("/api/v1/analysis/jobs", content);

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Fact]
	public async Task DevelopmentPublishesOpenApiForTheVersionedRoutesAsync()
	{
		using HttpResponseMessage response = await _client.GetAsync("/openapi/v1.json");

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		JsonElement paths = document.RootElement.GetProperty("paths");
		Assert.True(paths.TryGetProperty("/api/v1/games", out _));
		Assert.True(paths.TryGetProperty("/api/v1/analysis/jobs", out _));
		Assert.False(paths.TryGetProperty("/weatherforecast", out _));
	}

	[Fact]
	public async Task ProductionDoesNotPublishOpenApiAsync()
	{
		using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
		using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
		{
			BaseAddress = new Uri("https://localhost"),
			AllowAutoRedirect = false
		});
		using HttpResponseMessage response = await client.GetAsync("/openapi/v1.json");

		Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
	}

	public void Dispose() => _client.Dispose();
}
