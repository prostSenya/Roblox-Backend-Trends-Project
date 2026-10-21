using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Xml;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Adapters.YouTube;

/// <summary>Discovers public videos and collects current global counts through YouTube Data API v3.</summary>
public sealed class YouTubeSourceAdapter : ITrendSourceAdapter
{
	private const string VideosEndpoint = "https://www.googleapis.com/youtube/v3/videos";
	private const string SearchEndpoint = "https://www.googleapis.com/youtube/v3/search";
	private const string AdapterVersion = "youtube-data-v3.2";
	private const int MaximumEntityIds = 100;
	private const int BatchSize = 50;
	private const int MaximumAttempts = 3;
	private const int MaximumSearchPages = 2;
	private const int MaximumResponseBytes = 2 * 1024 * 1024;
	private const int MaximumQueryLength = 256;
	private const int MaximumCheckpointLength = 2048;
	private static readonly TimeSpan s_operationTimeout = TimeSpan.FromSeconds(15);
	private static readonly TimeSpan s_requestTimeout = TimeSpan.FromSeconds(5);
	private static readonly TimeSpan s_maximumRetryDelay = TimeSpan.FromSeconds(2);
	private readonly HttpClient? _httpClient;
	private readonly TimeProvider _timeProvider;
	private readonly string? _apiKey;

	/// <summary>Supports capability checks without creating a hidden HTTP client.</summary>
	public YouTubeSourceAdapter(string? apiKey = null)
	{
		_apiKey = apiKey;
		_timeProvider = TimeProvider.System;
	}

	public YouTubeSourceAdapter(HttpClient httpClient, TimeProvider timeProvider, string? apiKey)
	{
		ArgumentNullException.ThrowIfNull(httpClient);
		ArgumentNullException.ThrowIfNull(timeProvider);
		_httpClient = httpClient;
		_timeProvider = timeProvider;
		_apiKey = apiKey;
	}

	public string SourceId => "youtube";

	public async Task<SourceBatch<SourceEntity>> DiscoverAsync(DiscoveryRequest request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		cancellationToken.ThrowIfCancellationRequested();
		if (GetConfigurationError() is { } configurationError)
		{
			return Unavailable<SourceEntity>(configurationError);
		}
		bool hasQuery = string.IsNullOrWhiteSpace(request.Query) == false;
		if (request.ExternalEntityIds is null || request.Limit is < 1 or > MaximumEntityIds
			|| IsValidCheckpoint(request.Checkpoint) == false || request.Query?.Length > MaximumQueryLength
			|| request.Query?.Any(char.IsControl) == true || hasQuery && request.ExternalEntityIds.Count > 0)
		{
			return Unavailable<SourceEntity>("invalid_source_request");
		}
		if (hasQuery == false && request.ExternalEntityIds.Count == 0)
		{
			return new(SourceAvailability.Manual, [], null, "video_ids_or_query_required");
		}
		if (hasQuery == false && (string.IsNullOrEmpty(request.Checkpoint) == false || TryParseIds(request.ExternalEntityIds, out _) == false))
		{
			return Unavailable<SourceEntity>("invalid_source_request");
		}

		using var timeout = new CancellationTokenSource(s_operationTimeout, _timeProvider);
		using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
		try
		{
			if (hasQuery)
			{
				return await SearchAsync(request, operation.Token);
			}
			TryParseIds(request.ExternalEntityIds, out string[] ids);
			VideoBatch batch = await ReadVideosAsync(ids.Take(request.Limit).ToArray(), operation.Token);
			return batch.ErrorCode is not null
				? Unavailable<SourceEntity>(batch.ErrorCode, batch.RetryNotBeforeUtc)
				: new(SourceAvailability.Available, batch.Videos.Select(ToEntity).ToArray(), null,
					batch.Videos.Count == 0 ? "entities_not_found" : "current_metadata_only");
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
		{
			return Unavailable<SourceEntity>("source_timeout");
		}
	}

	public async Task<SourceBatch<ObservationDto>> CollectAsync(CollectionRequest request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		cancellationToken.ThrowIfCancellationRequested();
		if (GetConfigurationError() is { } configurationError)
		{
			return Unavailable<ObservationDto>(configurationError);
		}
		if (string.IsNullOrEmpty(request.Region) == false || string.IsNullOrEmpty(request.Language) == false)
		{
			return Unavailable<ObservationDto>("regional_metrics_not_supported");
		}
		if (string.IsNullOrEmpty(request.Checkpoint) == false || TryParseIds(request.ExternalEntityIds, out string[] ids) == false)
		{
			return Unavailable<ObservationDto>("invalid_source_request");
		}

		using var timeout = new CancellationTokenSource(s_operationTimeout, _timeProvider);
		using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
		try
		{
			VideoBatch batch = await ReadVideosAsync(ids, operation.Token);
			if (batch.ErrorCode is not null)
			{
				return Unavailable<ObservationDto>(batch.ErrorCode, batch.RetryNotBeforeUtc);
			}
			var observations = new List<ObservationDto>();
			foreach (VideoData video in batch.Videos)
			{
				AddObservation(video, "views", "viewCount", video.Views, observations);
				AddObservation(video, "likes", "likeCount", video.Likes, observations);
				AddObservation(video, "comments", "commentCount", video.Comments, observations);
			}
			return new(SourceAvailability.Available, observations, null, observations.Count == 0 ? "metrics_unavailable" : "current_observations_only");
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
		{
			return Unavailable<ObservationDto>("source_timeout");
		}
	}

	private static SourceBatch<T> Unavailable<T>(string reason, DateTime? retryNotBeforeUtc = null) =>
		new(SourceAvailability.Unavailable, [], null, reason) { RetryNotBeforeUtc = retryNotBeforeUtc };

	private static bool IsValidVideoId(string? value)
	{
		return value is { Length: 11 } && value.All(character => character is >= 'A' and <= 'Z'
			or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-');
	}

	private static bool IsValidCheckpoint(string? value) => value is null
		|| value.Length <= MaximumCheckpointLength && value.Any(char.IsControl) == false;

	private static bool TryParseIds(IReadOnlyList<string>? values, out string[] ids)
	{
		ids = [];
		if (values is null || values.Count is < 1 or > MaximumEntityIds || values.Any(value => IsValidVideoId(value) == false))
		{
			return false;
		}
		ids = values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
		return true;
	}

	private static SourceEntity ToEntity(VideoData video) => new(video.Id, "video", video.Title,
		$"https://www.youtube.com/watch?v={video.Id}", video.ChannelTitle, CreatedAtUtc: video.PublishedAtUtc,
		ChannelId: video.ChannelId, MetadataObservedAtUtc: video.ObservedAtUtc, MetadataProvenance: video.MetadataProvenance,
		Description: video.Description, Tags: video.Tags, DurationSeconds: video.DurationSeconds, MetadataQuality: "observed",
		ContentMetadataObservedAtUtc: video.FullResource ? video.ObservedAtUtc : null,
		ContentMetadataProvenance: video.FullResource ? "https://www.googleapis.com/youtube/v3/videos#snippet,contentDetails" : null);

	private static string? ReadDescription(JsonElement snippet) => GetString(snippet, "description") is { Length: <= 5000 } text
		&& text.Contains('\0') == false ? text : null;

	private static string[]? ReadTags(JsonElement snippet)
	{
		if (snippet.TryGetProperty("tags", out JsonElement tags) == false || tags.ValueKind != JsonValueKind.Array || tags.GetArrayLength() > 250)
		{
			return null;
		}
		var values = new List<string>();
		int length = 0;
		foreach (JsonElement item in tags.EnumerateArray())
		{
			if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 } tag
				|| tag.Any(char.IsControl) || (length += tag.Length + (values.Count > 0 ? 1 : 0)) > 500)
			{
				return null;
			}
			values.Add(tag);
		}
		return values.ToArray();
	}

	private static long? ReadDuration(JsonElement item)
	{
		if (item.TryGetProperty("contentDetails", out JsonElement details) == false || details.ValueKind != JsonValueKind.Object
			|| GetString(details, "duration") is not { Length: > 0 and <= 64 } duration)
		{
			return null;
		}
		try
		{
			TimeSpan value = XmlConvert.ToTimeSpan(duration);
			return value.Ticks >= 0 && value.Ticks % TimeSpan.TicksPerSecond == 0 ? value.Ticks / TimeSpan.TicksPerSecond : null;
		}
		catch (Exception exception) when (exception is FormatException or OverflowException)
		{
			return null;
		}
	}

	private static string? GetString(JsonElement item, string property) => item.TryGetProperty(property, out JsonElement value)
		&& value.ValueKind == JsonValueKind.String ? value.GetString() : null;

	private static DateTime? GetUtcDate(JsonElement item, string property)
	{
		string? text = GetString(item, property);
		bool hasOffset = text is { Length: >= 6 } && text[^3] == ':' && text[^6] is '+' or '-';
		return text is not null && (text.EndsWith('Z') || hasOffset)
			&& item.GetProperty(property).TryGetDateTimeOffset(out DateTimeOffset value) && value.Year > 1
			? value.UtcDateTime : null;
	}

	private static decimal? GetCount(JsonElement statistics, string property)
	{
		if (statistics.ValueKind != JsonValueKind.Object || statistics.TryGetProperty(property, out JsonElement value) == false)
		{
			return null;
		}
		// YouTube represents unsigned counters as strings; decimal preserves integers above 2^53.
		string? text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null;
		return text is { Length: > 0 and <= 20 } && text.All(character => character is >= '0' and <= '9')
			&& ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong count) ? count : null;
	}

	private static bool IsRestricted(JsonElement item, JsonElement snippet)
	{
		string? title = GetString(snippet, "title");
		if (title is "Private video" or "Deleted video" or "[Private video]" or "[Deleted video]")
		{
			return true;
		}
		if (item.TryGetProperty("status", out JsonElement status) && status.ValueKind == JsonValueKind.Object
			&& (GetString(status, "privacyStatus") == "private" || GetString(status, "uploadStatus") is "deleted" or "failed" or "rejected"))
		{
			return true;
		}
		return item.TryGetProperty("contentDetails", out JsonElement details) && details.ValueKind == JsonValueKind.Object
			&& details.TryGetProperty("regionRestriction", out JsonElement restriction) && restriction.ValueKind == JsonValueKind.Object
			&& restriction.TryGetProperty("allowed", out JsonElement allowed) && allowed.ValueKind == JsonValueKind.Array && allowed.GetArrayLength() == 0;
	}

	private static bool TryReadVideo(JsonElement item, string? searchId, DateTime observedAtUtc, out VideoData? video)
	{
		video = null;
		if (item.ValueKind != JsonValueKind.Object || IsValidVideoId(searchId ?? GetString(item, "id")) == false
			|| item.TryGetProperty("snippet", out JsonElement snippet) == false || snippet.ValueKind != JsonValueKind.Object
			|| GetString(snippet, "title") is not { Length: > 0 } title || string.IsNullOrWhiteSpace(title) || IsRestricted(item, snippet))
		{
			return false;
		}
		item.TryGetProperty("statistics", out JsonElement statistics);
		string? channelId = GetString(snippet, "channelId");
		if (channelId is null || string.IsNullOrWhiteSpace(channelId) || channelId.Length > 128 || channelId.Any(char.IsControl))
		{
			channelId = null;
		}
		video = new VideoData(searchId ?? GetString(item, "id")!, title, GetString(snippet, "channelTitle"), GetUtcDate(snippet, "publishedAt"),
			GetCount(statistics, "viewCount"), GetCount(statistics, "likeCount"), GetCount(statistics, "commentCount"), observedAtUtc,
			channelId, searchId is null ? "https://www.googleapis.com/youtube/v3/videos#snippet" : "https://www.googleapis.com/youtube/v3/search#snippet",
			searchId is null ? ReadDescription(snippet) : null, searchId is null ? ReadTags(snippet) : null,
			searchId is null ? ReadDuration(item) : null, searchId is null);
		return true;
	}

	private string? GetConfigurationError()
	{
		if (string.IsNullOrWhiteSpace(_apiKey))
		{
			return "credentials_not_configured";
		}
		if (_apiKey.Length > 512 || _apiKey.Any(char.IsControl))
		{
			return "invalid_source_configuration";
		}
		return _httpClient is null ? "http_client_not_configured" : null;
	}

	private async Task<SourceBatch<SourceEntity>> SearchAsync(DiscoveryRequest request, CancellationToken cancellationToken)
	{
		var entities = new Dictionary<string, SourceEntity>(StringComparer.Ordinal);
		var seenTokens = new HashSet<string>(StringComparer.Ordinal);
		string? checkpoint = request.Checkpoint;
		if (string.IsNullOrEmpty(checkpoint) == false)
		{
			seenTokens.Add(checkpoint);
		}
		for (int page = 0; page < MaximumSearchPages; page++)
		{
			int maximumResults = Math.Min(BatchSize, request.Limit - entities.Count);
			string query = $"{SearchEndpoint}?part=snippet&type=video&maxResults={maximumResults.ToString(CultureInfo.InvariantCulture)}&q={Uri.EscapeDataString(request.Query!.Trim())}";
			if (string.IsNullOrEmpty(checkpoint) == false)
			{
				query += $"&pageToken={Uri.EscapeDataString(checkpoint)}";
			}
			ProviderResponse response = await ReadJsonAsync(new Uri(query), cancellationToken);
			using JsonDocument? document = response.Document;
			if (response.ErrorCode is not null)
			{
				return Unavailable<SourceEntity>(response.ErrorCode, response.RetryNotBeforeUtc);
			}
			JsonElement root = document!.RootElement;
			if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("items", out JsonElement items) == false
				|| items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > maximumResults)
			{
				return Unavailable<SourceEntity>("invalid_source_response");
			}
			foreach (JsonElement item in items.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.Object || item.TryGetProperty("id", out JsonElement id) == false
					|| id.ValueKind != JsonValueKind.Object || GetString(id, "kind") != "youtube#video")
				{
					continue;
				}
				string? videoId = GetString(id, "videoId");
				if (IsValidVideoId(videoId) && TryReadVideo(item, videoId, _timeProvider.GetUtcNow().UtcDateTime, out VideoData? video))
				{
					entities.TryAdd(videoId!, ToEntity(video!));
				}
			}
			checkpoint = GetString(root, "nextPageToken");
			if (IsValidCheckpoint(checkpoint) == false || string.IsNullOrEmpty(checkpoint) == false && seenTokens.Add(checkpoint) == false)
			{
				return Unavailable<SourceEntity>("invalid_source_response");
			}
			if (string.IsNullOrEmpty(checkpoint) || entities.Count >= request.Limit)
			{
				break;
			}
		}
		return new(SourceAvailability.Available, entities.Values.ToArray(), checkpoint, entities.Count == 0 ? "entities_not_found" : "search_results_only");
	}

	private async Task<VideoBatch> ReadVideosAsync(string[] ids, CancellationToken cancellationToken)
	{
		var videos = new List<VideoData>();
		foreach (string[] chunk in ids.Chunk(BatchSize))
		{
			string query = $"{VideosEndpoint}?part=statistics%2Csnippet%2CcontentDetails&id={Uri.EscapeDataString(string.Join(',', chunk))}";
			ProviderResponse response = await ReadJsonAsync(new Uri(query), cancellationToken);
			using JsonDocument? document = response.Document;
			if (response.ErrorCode is not null)
			{
				return new([], response.ErrorCode, response.RetryNotBeforeUtc);
			}
			JsonElement root = document!.RootElement;
			if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("items", out JsonElement items) == false
				|| items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > chunk.Length)
			{
				return new([], "invalid_source_response");
			}
			var requested = chunk.ToHashSet(StringComparer.Ordinal);
			var seen = new HashSet<string>(StringComparer.Ordinal);
			DateTime observedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
			int initialCount = videos.Count;
			foreach (JsonElement item in items.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.Object && GetString(item, "id") is { } id && requested.Contains(id)
					&& seen.Add(id) && TryReadVideo(item, null, observedAtUtc, out VideoData? video))
				{
					videos.Add(video!);
				}
			}
			if (videos.Count == initialCount && items.GetArrayLength() > 0)
			{
				return new([], "invalid_source_response");
			}
		}
		return new(videos, null);
	}

	private async Task<ProviderResponse> ReadJsonAsync(Uri uri, CancellationToken cancellationToken)
	{
		for (int attempt = 0; attempt < MaximumAttempts; attempt++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			TimeSpan delay = TimeSpan.FromMilliseconds(200 * (attempt + 1));
			string reason;
			using var timeout = new CancellationTokenSource(s_requestTimeout, _timeProvider);
			using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
			try
			{
				using var request = new HttpRequestMessage(HttpMethod.Get, uri);
				request.Headers.Accept.ParseAdd("application/json");
				request.Headers.Add("X-Goog-Api-Key", _apiKey);
				using HttpResponseMessage response = await _httpClient!.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestCancellation.Token);
				if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
				{
					reason = response.StatusCode == HttpStatusCode.TooManyRequests ? "rate_limited" : "source_temporarily_unavailable";
					delay = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date - _timeProvider.GetUtcNow()) ?? delay;
				}
				else if (response.IsSuccessStatusCode == false)
				{
					string error = response.StatusCode == HttpStatusCode.Forbidden
						? await GetForbiddenReasonAsync(response, requestCancellation.Token)
						: response.StatusCode == HttpStatusCode.Unauthorized ? "source_access_denied" : "source_request_rejected";
					return new(null, error);
				}
				else
				{
					await response.Content.LoadIntoBufferAsync(MaximumResponseBytes, requestCancellation.Token);
					await using Stream stream = await response.Content.ReadAsStreamAsync(requestCancellation.Token);
					return new(await JsonDocument.ParseAsync(stream, cancellationToken: requestCancellation.Token), null);
				}
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
			{
				reason = "source_timeout";
			}
			catch (HttpRequestException)
			{
				reason = "source_network_error";
			}
			catch (JsonException)
			{
				return new(null, "invalid_source_response");
			}
			if (attempt == MaximumAttempts - 1 || delay > s_maximumRetryDelay)
			{
				DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
				DateTime retryAt = now.AddTicks(Math.Clamp(delay.Ticks, 0, DateTime.MaxValue.Ticks - now.Ticks));
				return new(null, reason, retryAt);
			}
			if (delay > TimeSpan.Zero)
			{
				await Task.Delay(delay, _timeProvider, cancellationToken);
			}
		}
		return new(null, "source_temporarily_unavailable");
	}

	private async Task<string> GetForbiddenReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
	{
		try
		{
			await response.Content.LoadIntoBufferAsync(MaximumResponseBytes, cancellationToken);
			await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
			using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
			if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("error", out JsonElement error)
				&& error.ValueKind == JsonValueKind.Object && error.TryGetProperty("errors", out JsonElement errors) && errors.ValueKind == JsonValueKind.Array
				&& errors.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.Object
					&& GetString(item, "reason") is "quotaExceeded" or "dailyLimitExceeded" or "dailyLimitExceededUnreg"))
			{
				return "quota_exceeded";
			}
		}
		catch (JsonException)
		{
			// A restricted response body never becomes an observation or a public error message.
		}
		return "source_access_denied";
	}

	private void AddObservation(VideoData video, string metric, string field, decimal? value, ICollection<ObservationDto> observations)
	{
		if (value is null)
		{
			return;
		}
		string provenance = JsonSerializer.Serialize(new
		{
			url = VideosEndpoint, videoId = video.Id, field = $"statistics.{field}",
			measurement = metric == "views" ? "cumulative" : "gauge", actualValue = value.Value
		});
		observations.Add(new ObservationDto(SourceId, video.Id, "video", metric, value.Value, "count", video.ObservedAtUtc,
			video.ObservedAtUtc, video.ObservedAtUtc, video.ObservedAtUtc, null, null, "observed", provenance, AdapterVersion));
	}

	private sealed record VideoData(string Id, string Title, string? ChannelTitle, DateTime? PublishedAtUtc,
		decimal? Views, decimal? Likes, decimal? Comments, DateTime ObservedAtUtc, string? ChannelId, string MetadataProvenance,
		string? Description, string[]? Tags, long? DurationSeconds, bool FullResource);

	private sealed record VideoBatch(IReadOnlyList<VideoData> Videos, string? ErrorCode, DateTime? RetryNotBeforeUtc = null);

	private sealed record ProviderResponse(JsonDocument? Document, string? ErrorCode, DateTime? RetryNotBeforeUtc = null);
}
