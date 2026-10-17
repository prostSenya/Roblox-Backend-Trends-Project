using System.Net;
using System.Net.Http.Json;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class GoogleTrendsImportApiTests(DevelopmentApiFactory factory) : IClassFixture<DevelopmentApiFactory>
{
	private const string Path = "/api/v1/search-imports";

	[Theory]
	[InlineData(true, HttpStatusCode.Created)]
	[InlineData(false, HttpStatusCode.OK)]
	public async Task SuccessfulImportReturnsDetailAndOnlyNewImportHasLocation(bool created, HttpStatusCode expected)
	{
		var service = new FakeImports { Created = created };
		using var configured = Configure(service);
		using var client = configured.CreateClient();
		using HttpResponseMessage response = await client.PostAsJsonAsync(Path + "/google-trends", Request());
		Assert.Equal(expected, response.StatusCode);
		GoogleTrendsImportDto actual = (await response.Content.ReadFromJsonAsync<GoogleTrendsImportDto>())!;
		Assert.Equal(service.Detail.Id, actual.Id);
		Assert.Equal("manual_reported", actual.DataQuality);
		Assert.Equal(service.Detail.Context, actual.Context);
		Assert.Equal(created ? Path + "/" + actual.Id.ToString("D") : null, response.Headers.Location?.OriginalString);
		Assert.Equal(1, service.ImportCalls);
	}

	[Theory]
	[InlineData(BackendResultKind.Invalid, HttpStatusCode.BadRequest)]
	[InlineData(BackendResultKind.NotFound, HttpStatusCode.NotFound)]
	[InlineData(BackendResultKind.Conflict, HttpStatusCode.Conflict)]
	[InlineData(BackendResultKind.Unavailable, HttpStatusCode.ServiceUnavailable)]
	public async Task StorageResultsHaveSafeHttpStatuses(BackendResultKind kind, HttpStatusCode expected)
	{
		var service = new FakeImports { Failure = kind };
		using var configured = Configure(service);
		using var client = configured.CreateClient();
		using HttpResponseMessage response = await client.PostAsJsonAsync(Path + "/google-trends", Request());
		Assert.Equal(expected, response.StatusCode);
		Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
		Assert.Null(response.Headers.Location);
		Assert.DoesNotContain("classification", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
	}

	[Theory]
	[InlineData("?page=0")]
	[InlineData("?pageSize=101")]
	[InlineData("?page=1000001")]
	[InlineData("?page=abc")]
	[InlineData("/00000000-0000-0000-0000-000000000000")]
	public async Task InvalidReadRequestsDoNotReachStorage(string suffix)
	{
		var service = new FakeImports();
		using var configured = Configure(service);
		using var client = configured.CreateClient();
		Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Path + suffix)).StatusCode);
		Assert.Equal(0, service.ReadCalls);
	}

	[Fact]
	public async Task ListPassesValidatedPaginationAndDetailUsesRequestedIdentity()
	{
		var service = new FakeImports();
		using var configured = Configure(service);
		using var client = configured.CreateClient();
		PagedResult<GoogleTrendsImportSummaryDto> page = (await client.GetFromJsonAsync<PagedResult<GoogleTrendsImportSummaryDto>>(Path + "?page=2&pageSize=3"))!;
		Assert.Equal(2, page.Page);
		Assert.Equal(3, page.PageSize);
		Assert.Equal(new PageQuery(2, 3), service.LastQuery);
		GoogleTrendsImportDto detail = (await client.GetFromJsonAsync<GoogleTrendsImportDto>(Path + "/" + service.Detail.Id))!;
		Assert.Equal(service.Detail.Id, detail.Id);
		Assert.Equal(service.Detail.Id, service.LastId);
	}

	[Theory]
	[InlineData("null")]
	[InlineData("{")]
	[InlineData("")]
	public async Task MalformedJsonFailsBeforeStorage(string json)
	{
		var service = new FakeImports();
		using var configured = Configure(service);
		using var client = configured.CreateClient();
		using HttpResponseMessage response = await client.PostAsync(Path + "/google-trends", new StringContent(json, Encoding.UTF8, "application/json"));
		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Equal(0, service.ImportCalls);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task BodyLimitIsEnforcedBeforeParsingWithOrWithoutContentLength(bool chunked)
	{
		var service = new FakeImports();
		using var configured = Configure(service);
		using var client = configured.CreateClient();
		string json = JsonSerializer.Serialize(new { csvText = new string('x', 512 * 1024) });
		using HttpContent content = chunked ? new UnknownLengthContent(json) : new StringContent(json, Encoding.UTF8, "application/json");
		if (chunked) { Assert.Null(content.Headers.ContentLength); }
		using HttpResponseMessage response = await client.PostAsync(Path + "/google-trends", content);
		Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
		Assert.Equal(0, service.ImportCalls);
	}

	[Theory]
	[InlineData("")]
	[InlineData("not a time series CSV")]
	public async Task UnconfiguredStorageStillRejectsInvalidImportBefore503(string csv)
	{
		using var client = factory.CreateClient();
		Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Path + "/google-trends", Request() with { CsvText = csv })).StatusCode);
	}

	[Fact]
	public async Task UnconfiguredReadsAndValidImportExposeUnavailableWithoutFakeAcceptance()
	{
		using var client = factory.CreateClient();
		Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(Path)).StatusCode);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(Path + "/" + Guid.NewGuid())).StatusCode);
		using HttpResponseMessage response = await client.PostAsJsonAsync(Path + "/google-trends", Request());
		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		Assert.Null(response.Headers.Location);
		Assert.Contains("persistence_not_configured", await response.Content.ReadAsStringAsync());
	}

	private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Configure(FakeImports service) =>
		factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
		{
			services.RemoveAll<IGoogleTrendsImports>();
			services.AddSingleton<IGoogleTrendsImports>(service);
		}));

	private static GoogleTrendsImportRequestDto Request()
	{
		DateTime now = DateTime.UtcNow;
		DateTime end = now.Date;
		DateTime start = end.AddDays(-30);
		string csv = "Day,Fruit Tycoon\n" + string.Join('\n', Enumerable.Range(0, 30)
			.Select(day => start.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ",50"));
		return new(Guid.NewGuid(), csv, "https://trends.google.com/trends/explore?q=Fruit%20Tycoon", now, "Fixture researcher", false,
			new(start, end, "", "UTC", "web", 0, true), [new(1, "Fruit Tycoon", 1, "search_term", "Fruit Tycoon")]);
	}

	private sealed class FakeImports : IGoogleTrendsImports
	{
		public bool Created { get; init; } = true;
		public BackendResultKind? Failure { get; init; }
		public int ImportCalls { get; private set; }
		public int ReadCalls { get; private set; }
		public PageQuery? LastQuery { get; private set; }
		public Guid? LastId { get; private set; }
		public GoogleTrendsImportDto Detail { get; } = new(Guid.NewGuid(), "google_trends", "manual_reported", "relative_interest_fixture",
			"context", "csvhash", Request().SourceUrl, DateTime.UtcNow.AddMinutes(-1), "Fixture", Request().Context, [], DateTime.UtcNow, DateTime.UtcNow.AddDays(1));
		public Task<BackendResult<GoogleTrendsImportResultDto>> ImportAsync(GoogleTrendsImportRequestDto request, CancellationToken cancellationToken)
		{
			ImportCalls++;
			return Task.FromResult(Failure switch
			{
				BackendResultKind.Invalid => BackendResult<GoogleTrendsImportResultDto>.Invalid("invalid_import_fixture"),
				BackendResultKind.NotFound => BackendResult<GoogleTrendsImportResultDto>.NotFound(),
				BackendResultKind.Conflict => BackendResult<GoogleTrendsImportResultDto>.Conflict("import_identity_conflict"),
				BackendResultKind.Unavailable => BackendResult<GoogleTrendsImportResultDto>.Unavailable("storage_unavailable"),
				_ => BackendResult<GoogleTrendsImportResultDto>.Success(new(Created, Detail))
			});
		}
		public Task<BackendResult<GoogleTrendsImportDto>> GetAsync(Guid id, CancellationToken cancellationToken)
		{
			ReadCalls++; LastId = id;
			return Task.FromResult(BackendResult<GoogleTrendsImportDto>.Success(Detail));
		}
		public Task<BackendResult<PagedResult<GoogleTrendsImportSummaryDto>>> ListAsync(PageQuery query, CancellationToken cancellationToken)
		{
			ReadCalls++; LastQuery = query;
			return Task.FromResult(BackendResult<PagedResult<GoogleTrendsImportSummaryDto>>.Success(new([], query.Page, query.PageSize, 0)));
		}
	}

	private sealed class UnknownLengthContent : HttpContent
	{
		private readonly byte[] _bytes;
		public UnknownLengthContent(string json)
		{
			_bytes = Encoding.UTF8.GetBytes(json);
			Headers.ContentType = new("application/json");
		}
		protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_bytes).AsTask();
		protected override bool TryComputeLength(out long length) { length = 0; return false; }
	}
}
