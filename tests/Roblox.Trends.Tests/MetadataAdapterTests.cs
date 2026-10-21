using System.Net;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Adapters.YouTube;
using Roblox.Trends.Application.Sources;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class MetadataAdapterTests
{
	private static readonly DateTimeOffset s_now = new(2026, 10, 21, 10, 0, 0, TimeSpan.Zero);

	[Fact]
	public async Task RobloxCreatorAndIconsUseProviderIdentityRatherThanThumbnailOrder()
	{
		using var handler = new FixtureHandler(request => request.RequestUri!.Host == "games.roblox.com" ? """
			{"data":[{"id":1,"rootPlaceId":11,"name":"A","creator":{"id":7,"type":"Group","name":"Same name"},"created":"2026-01-01T00:00:00Z","updated":"2026-10-20T00:00:00Z"},
			{"id":2,"rootPlaceId":22,"name":"B","creator":{"id":7,"type":"User","name":"Same name"}}]}
			""" : """
			{"data":[{"targetId":2,"state":"Completed","imageUrl":"https://tr.rbxcdn.com/b.png"},
			{"targetId":1,"state":"Completed","imageUrl":"https://tr.rbxcdn.com/a.png"}]}
			""");
		using var client = new HttpClient(handler);
		var source = new RobloxSourceAdapter(client, new FixedClock());
		SourceBatch<SourceEntity> result = await source.DiscoverAsync(new(null, ["1", "2"], 2, null), default);
		SourceEntity first = Assert.Single(result.Items, row => row.ExternalEntityId == "1");
		Assert.Equal(7, first.CreatorId);
		Assert.Equal("Group", first.CreatorType);
		Assert.Equal("https://www.roblox.com/games/11", first.Url);
		Assert.Equal("https://tr.rbxcdn.com/a.png", first.IconUrl);
		Assert.Equal(s_now.UtcDateTime, first.IconObservedAtUtc);
		Assert.StartsWith("https://thumbnails.roblox.com/v1/games/icons?", first.IconProvenance);
		Assert.Equal("User", Assert.Single(result.Items, row => row.ExternalEntityId == "2").CreatorType);
		Assert.Equal(2, handler.Calls);
	}

	[Theory]
	[InlineData("https://rbxcdn.com.evil.invalid/image.png", "Completed", 1)]
	[InlineData("http://tr.rbxcdn.com/image.png", "Completed", 1)]
	[InlineData("https://tr.rbxcdn.com/image.png", "Pending", 1)]
	[InlineData("https://tr.rbxcdn.com/image.png", "Completed", 99)]
	public async Task AnUnusableIconNeverInvalidatesGameMetadata(string url, string state, long target)
	{
		using var handler = new FixtureHandler(request => request.RequestUri!.Host == "games.roblox.com"
			? "{\"data\":[{\"id\":1,\"name\":\"A\"}]}"
			: JsonSerializer.Serialize(new { data = new[] { new { targetId = target, state, imageUrl = url } } }));
		using var client = new HttpClient(handler);
		SourceBatch<SourceEntity> result = await new RobloxSourceAdapter(client, new FixedClock()).DiscoverAsync(new(null, ["1"], 1, null), default);
		Assert.Equal(SourceAvailability.Available, result.Availability);
		Assert.Null(Assert.Single(result.Items).IconUrl);
		Assert.Null(result.Items.Single().CreatorId);
	}

	[Fact]
	public async Task FullYouTubeMetadataPreservesTagsEmptyDescriptionAndIsoDuration()
	{
		using var handler = new FixtureHandler(_ => """
			{"items":[{"id":"AbCdEfGhI_1","snippet":{"title":"Video","description":"","tags":["space","кооперация"],"channelId":"UC_actual"},"contentDetails":{"duration":"PT1H2M3S"}}]}
			""");
		using var client = new HttpClient(handler);
		SourceEntity result = Assert.Single((await new YouTubeSourceAdapter(client, new FixedClock(), "fixture-key")
			.DiscoverAsync(new(null, ["AbCdEfGhI_1"], 1, null), default)).Items);
		Assert.Equal(string.Empty, result.Description);
		Assert.Equal(new[] { "space", "кооперация" }, result.Tags);
		Assert.Equal(3723, result.DurationSeconds);
		Assert.Equal(s_now.UtcDateTime, result.ContentMetadataObservedAtUtc);
		Assert.Contains("videos#snippet,contentDetails", result.ContentMetadataProvenance);
	}

	[Fact]
	public async Task SearchSnippetCannotPretendToHaveFullVideoDetails()
	{
		using var handler = new FixtureHandler(_ => """
			{"items":[{"id":{"kind":"youtube#video","videoId":"AbCdEfGhI_1"},"snippet":{"title":"Video","description":"truncated search description","tags":["invented"],"channelId":"UC_actual"},"contentDetails":{"duration":"PT1H"}}]}
			""");
		using var client = new HttpClient(handler);
		SourceEntity result = Assert.Single((await new YouTubeSourceAdapter(client, new FixedClock(), "fixture-key")
			.DiscoverAsync(new("search", [], 1, null), default)).Items);
		Assert.Null(result.Description);
		Assert.Null(result.Tags);
		Assert.Null(result.DurationSeconds);
		Assert.Null(result.ContentMetadataObservedAtUtc);
	}

	[Theory]
	[InlineData("-PT3S")]
	[InlineData("PT0.5S")]
	[InlineData("invalid")]
	public async Task InvalidOrFractionalDurationDoesNotBecomeAZero(string duration)
	{
		using var handler = new FixtureHandler(_ => JsonSerializer.Serialize(new { items = new[] {
			new { id="AbCdEfGhI_1", snippet=new {title="Video"},contentDetails=new {duration} } } }));
		using var client = new HttpClient(handler);
		SourceEntity result = Assert.Single((await new YouTubeSourceAdapter(client, new FixedClock(), "fixture-key")
			.DiscoverAsync(new(null, ["AbCdEfGhI_1"], 1, null), default)).Items);
		Assert.Null(result.DurationSeconds);
	}

	private sealed class FixedClock : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => s_now;
	}

	private sealed class FixtureHandler(Func<HttpRequestMessage, string> reply) : HttpMessageHandler
	{
		public int Calls { get; private set; }
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Calls++;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
				{ Content = new StringContent(reply(request), Encoding.UTF8, "application/json") });
		}
	}
}
