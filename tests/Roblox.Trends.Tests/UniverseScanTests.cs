using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Sources;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class UniverseScanTests
{
	[Fact]
	public async Task OneRequestDiscoversZeroOnlineAndItsMetadataWithoutIconsOrInventedMissingGames()
	{
		using var http = new HttpClient(new ResponseHandler("""
			{"data":[{"id":12,"name":"New game","rootPlaceId":99999999999999,
			"creator":{"id":7,"name":"Creator","type":"User"},"playing":0,"visits":0,"favoritedCount":0}]}
			"""));
		var source = new RobloxSourceAdapter(http, TimeProvider.System);
		UniverseScanBatch result = await source.ReadAsync([11,12,13], default);
		Assert.Equal(SourceAvailability.Available, result.Availability);
		Assert.Equal("12", Assert.Single(result.Entities).ExternalEntityId);
		Assert.Equal(99999999999999, result.Entities[0].RootPlaceId);
		Assert.Equal(3, result.Observations.Count);
		Assert.All(result.Observations, point => Assert.Equal(0, point.Value));
		Assert.All(result.Observations, point => Assert.Equal("12", point.ExternalEntityId));
		Assert.Null(result.Entities[0].IconUrl);
	}

	[Theory]
	[InlineData("{\"data\":[]}")]
	[InlineData("{\"data\":[{\"id\":0,\"isContentRestricted\":true,\"name\":\"[TITLE UNAVAILABLE]\"}]}")]
	public async Task EmptyOrRestrictedResponseIsSuccessfulButCreatesNoFacts(string json)
	{
		using var http = new HttpClient(new ResponseHandler(json));
		UniverseScanBatch result = await new RobloxSourceAdapter(http, TimeProvider.System).ReadAsync([12], default);
		Assert.Equal(SourceAvailability.Available, result.Availability);
		Assert.Empty(result.Entities);
		Assert.Empty(result.Observations);
	}

	[Theory]
	[InlineData("{\"data\":[{\"id\":12,\"name\":\"A\"},{\"id\":12,\"name\":\"A\"}]}")]
	[InlineData("{\"data\":[{\"id\":999,\"name\":\"Unrequested\"}]}")]
	[InlineData("{\"data\":[{\"id\":12,\"name\":\"A\"},null]}")]
	public async Task MalformedOrUnrelatedResponseCannotAdvanceTheScan(string json)
	{
		using var http = new HttpClient(new ResponseHandler(json));
		var adapter = new RobloxSourceAdapter(http, TimeProvider.System);
		var store = new Store();
		var error = await Assert.ThrowsAsync<JobExecutionException>(() =>
			new UniverseScanJobHandler(adapter, store).ExecuteAsync(Lease([12]), default));
		Assert.Equal("invalid_source_response", error.Code);
		Assert.Equal(0, store.Calls);
	}

	[Fact]
	public async Task ProviderRetryAfterDoesNotCommitProgress()
	{
		using var http = new HttpClient(new ResponseHandler("{}", HttpStatusCode.TooManyRequests));
		var store = new Store();
		var error = await Assert.ThrowsAsync<JobExecutionException>(() =>
			new UniverseScanJobHandler(new RobloxSourceAdapter(http, TimeProvider.System), store)
				.ExecuteAsync(Lease([12]), default));
		Assert.True(error.Retryable);
		Assert.Equal("rate_limited", error.Code);
		Assert.NotNull(error.RetryNotBeforeUtc);
		Assert.Equal(0, store.Calls);
	}

	[Fact]
	public async Task InvalidPayloadCannotIssueARequest()
	{
		var source = new Source();
		await Assert.ThrowsAsync<JobExecutionException>(() =>
			new UniverseScanJobHandler(source, new Store()).ExecuteAsync(Lease([12,14]), default));
		Assert.Equal(0, source.Calls);
	}

	[Fact]
	public void RangeValidationRejectsDuplicatesOverflowAndNonUtc()
	{
		DateTime today = DateTime.UtcNow.Date;
		Assert.Throws<ArgumentException>(() => new UniverseScanJobPayload([1,1], today, 1, 0).Validate());
		Assert.Throws<ArgumentException>(() => new UniverseScanJobPayload([long.MaxValue], today, 1, 0).Validate());
		Assert.Throws<ArgumentException>(() => new UniverseScanJobPayload([1], DateTime.SpecifyKind(today, DateTimeKind.Unspecified), 1, 0).Validate());
		Assert.Throws<ArgumentOutOfRangeException>(() => new UniverseScanOptions { MaximumBatchesPerDay = 0 }.Validate());
	}

	private static JobLease Lease(long[] ids) => new(Guid.NewGuid(), UniverseScanJobPayload.JobType,
		JsonSerializer.Serialize(new UniverseScanJobPayload(ids, DateTime.UtcNow.Date, 1, 0),
			new JsonSerializerOptions(JsonSerializerDefaults.Web)), "roblox", Guid.NewGuid(), DateTime.UtcNow.AddMinutes(2), 1, null);

	private sealed class Store : IUniverseScanStore
	{
		public int Calls { get; private set; }
		public Task<bool> CommitAsync(JobLease lease, UniverseScanJobPayload request, UniverseScanBatch batch, CancellationToken cancellationToken)
		{
			Calls++;
			return Task.FromResult(true);
		}
	}

	private sealed class Source : IUniverseScanSource
	{
		public int Calls { get; private set; }
		public Task<UniverseScanBatch> ReadAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken)
		{
			Calls++;
			return Task.FromResult(new UniverseScanBatch(SourceAvailability.Available, [], []));
		}
	}

	private sealed class ResponseHandler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
	{
		private int _requests;
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Assert.Equal(1, ++_requests);
			Assert.Equal("games.roblox.com", request.RequestUri!.Host);
			Assert.Equal("/v1/games", request.RequestUri.AbsolutePath);
			var response = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
			if (status == HttpStatusCode.TooManyRequests)
			{
				response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
			}
			return Task.FromResult(response);
		}
	}
}
