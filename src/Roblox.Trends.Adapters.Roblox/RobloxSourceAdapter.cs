using System.Globalization;
using System.Net;
using System.Text.Json;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>Reads current public game details. It does not supply historical or regional measurements.</summary>
public sealed class RobloxSourceAdapter : ITrendSourceAdapter, IUniverseScanSource
{
	private const int MaximumEntityIds = 100;
	private const int BatchSize = 50;
	private const int MaximumAttempts = 3;
	private const int MaximumResponseBytes = 2 * 1024 * 1024;
	private const string AdapterVersion = "roblox-games-v1.0";
	private static readonly TimeSpan s_operationTimeout = TimeSpan.FromSeconds(15);
	private static readonly TimeSpan s_maximumRetryDelay = TimeSpan.FromSeconds(2);
	private static readonly TimeSpan s_iconTimeout = TimeSpan.FromSeconds(5);
	private readonly HttpClient _httpClient;
	private readonly TimeProvider _timeProvider;

	public RobloxSourceAdapter(HttpClient httpClient, TimeProvider timeProvider)
	{
		ArgumentNullException.ThrowIfNull(httpClient);
		ArgumentNullException.ThrowIfNull(timeProvider);
		_httpClient = httpClient;
		_timeProvider = timeProvider;
	}

	public string SourceId => "roblox";

	public async Task<UniverseScanBatch> ReadAsync(IReadOnlyList<long> universeIds, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(universeIds);
		if (universeIds.Count is < 1 or > UniverseScanJobPayload.MaximumBatchSize
			|| universeIds.Any(id => id <= 0) || universeIds.Distinct().Count() != universeIds.Count)
		{
			throw new ArgumentException("A scan requires up to 50 distinct positive Universe IDs.", nameof(universeIds));
		}
		GameBatch batch = await ReadGamesAsync(universeIds.ToArray(), cancellationToken, forScanning: true);
		var observations = new List<ObservationDto>();
		foreach (GameData game in batch.Games)
		{
			AddObservation(game, "visits", "visits", game.Visits, "count", "cumulative", observations);
			AddObservation(game, "ccu", "playing", game.Playing, "concurrent_players", "gauge", observations);
			AddObservation(game, "favorites", "favoritedCount", game.Favorites, "count", "gauge", observations);
		}
		SourceEntity[] entities = batch.Games.Select(game => new SourceEntity(
			game.Id.ToString(CultureInfo.InvariantCulture), "game", game.Name,
			game.RootPlaceId is null ? null : $"https://www.roblox.com/games/{game.RootPlaceId.Value.ToString(CultureInfo.InvariantCulture)}",
			game.DeveloperName, game.RootPlaceId, game.CreatedAtUtc, game.UpdatedAtUtc,
			MetadataObservedAtUtc: game.ObservedAtUtc, MetadataProvenance: "roblox-games-v1", Description: game.Description,
			CreatorId: game.CreatorId, CreatorType: game.CreatorType, MetadataQuality: "observed")).ToArray();
		return new(batch.Availability, entities, observations, batch.ReasonCode, batch.RetryNotBeforeUtc);
	}

	public async Task<SourceBatch<SourceEntity>> DiscoverAsync(DiscoveryRequest request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		cancellationToken.ThrowIfCancellationRequested();
		if (string.IsNullOrWhiteSpace(request.Query) == false || request.ExternalEntityIds?.Count == 0)
		{
			return new(SourceAvailability.Manual, [], null, "explicit_universe_ids_required");
		}

		if (request.Limit is <= 0 or > MaximumEntityIds || string.IsNullOrEmpty(request.Checkpoint) == false ||
			TryParseIds(request.ExternalEntityIds, out long[] ids) == false)
		{
			return new(SourceAvailability.Unavailable, [], null, "invalid_source_request");
		}

		GameBatch batch = await ReadGamesAsync(ids.Take(request.Limit).ToArray(), cancellationToken);
		IReadOnlyDictionary<long, IconData> icons = batch.Availability == SourceAvailability.Available
			? await ReadIconsAsync(batch.Games.Select(game => game.Id).ToArray(), cancellationToken)
			: new Dictionary<long, IconData>();
		SourceEntity[] entities = batch.Games.Select(game => new SourceEntity(
			game.Id.ToString(CultureInfo.InvariantCulture), "game", game.Name,
			game.RootPlaceId is null ? null : $"https://www.roblox.com/games/{game.RootPlaceId.Value.ToString(CultureInfo.InvariantCulture)}",
			game.DeveloperName, game.RootPlaceId, game.CreatedAtUtc, game.UpdatedAtUtc,
			MetadataObservedAtUtc: game.ObservedAtUtc, MetadataProvenance: "roblox-games-v1", Description: game.Description,
			CreatorId: game.CreatorId, CreatorType: game.CreatorType,
			IconUrl: icons.GetValueOrDefault(game.Id)?.Url, IconObservedAtUtc: icons.GetValueOrDefault(game.Id)?.ObservedAtUtc,
			IconProvenance: icons.GetValueOrDefault(game.Id)?.Provenance, MetadataQuality: "observed")).ToArray();
		return new(batch.Availability, entities, null, batch.ReasonCode) { RetryNotBeforeUtc = batch.RetryNotBeforeUtc };
	}

	public async Task<SourceBatch<ObservationDto>> CollectAsync(CollectionRequest request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		cancellationToken.ThrowIfCancellationRequested();
		if (string.IsNullOrEmpty(request.Region) == false || string.IsNullOrEmpty(request.Language) == false)
		{
			return new(SourceAvailability.Unavailable, [], null, "regional_metrics_not_supported");
		}

		if (string.IsNullOrEmpty(request.Checkpoint) == false || TryParseIds(request.ExternalEntityIds, out long[] ids) == false)
		{
			return new(SourceAvailability.Unavailable, [], null, "invalid_source_request");
		}

		GameBatch batch = await ReadGamesAsync(ids, cancellationToken);
		var observations = new List<ObservationDto>();
		foreach (GameData game in batch.Games)
		{
			AddObservation(game, "visits", "visits", game.Visits, "count", "cumulative", observations);
			AddObservation(game, "ccu", "playing", game.Playing, "concurrent_players", "gauge", observations);
			AddObservation(game, "favorites", "favoritedCount", game.Favorites, "count", "gauge", observations);
		}

		string? reasonCode = batch.ReasonCode;
		if (batch.Availability == SourceAvailability.Available)
		{
			reasonCode = observations.Count == 0 ? "metrics_unavailable" : "current_observations_only";
		}

		return new(batch.Availability, observations, null, reasonCode) { RetryNotBeforeUtc = batch.RetryNotBeforeUtc };
	}

	private async Task<GameBatch> ReadGamesAsync(long[] ids, CancellationToken cancellationToken, bool forScanning = false)
	{
		using var timeout = new CancellationTokenSource(s_operationTimeout, _timeProvider);
		using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
		var games = new List<GameData>();
		try
		{
			foreach (long[] chunk in ids.Chunk(BatchSize))
			{
				string query = string.Join(",", chunk.Select(id => id.ToString(CultureInfo.InvariantCulture)));
				var endpoint = new Uri($"https://games.roblox.com/v1/games?universeIds={query}");
				GameBatch batch = await ReadBatchAsync(endpoint, chunk.ToHashSet(), operation.Token, forScanning);
				if (batch.Availability != SourceAvailability.Available)
				{
					return new(batch.Availability, [], batch.ReasonCode, batch.RetryNotBeforeUtc);
				}

				games.AddRange(batch.Games);
			}

			return new(SourceAvailability.Available, games, games.Count == 0 ? "entities_not_found" : null);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
		{
			return new(SourceAvailability.Unavailable, [], "source_timeout");
		}
		catch (HttpRequestException)
		{
			return new(SourceAvailability.Unavailable, [], "source_network_error");
		}
        catch (RobloxSharedBudgetDeferredException exception)
        {
            return new(SourceAvailability.Unavailable, [], exception.ReasonCode, exception.RetryAtUtc);
        }
        catch (JsonException)
        {
            return new(SourceAvailability.Unavailable, [], "invalid_source_response");
        }
	}

	private async Task<GameBatch> ReadBatchAsync(Uri endpoint, HashSet<long> requestedIds, CancellationToken cancellationToken,
		bool forScanning = false)
	{
		for (int attempt = 0; attempt < MaximumAttempts; attempt++)
		{
			using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
			request.Headers.Accept.ParseAdd("application/json");
			using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
			if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
			{
				string reasonCode = response.StatusCode == HttpStatusCode.TooManyRequests ? "rate_limited" : "source_temporarily_unavailable";
				TimeSpan delay = response.Headers.RetryAfter?.Delta ??
					(response.Headers.RetryAfter?.Date - _timeProvider.GetUtcNow()) ?? TimeSpan.FromMilliseconds(200 * (attempt + 1));
				if (attempt == MaximumAttempts - 1 || delay > s_maximumRetryDelay)
				{
					DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
					DateTime retryAt = now.AddTicks(Math.Clamp(delay.Ticks, 0, DateTime.MaxValue.Ticks - now.Ticks));
					return new(SourceAvailability.Unavailable, [], reasonCode, retryAt);
				}

				if (delay > TimeSpan.Zero)
				{
					await Task.Delay(delay, _timeProvider, cancellationToken);
				}

				continue;
			}

			if (response.IsSuccessStatusCode == false)
			{
				string reasonCode = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
					? "source_access_denied" : "source_request_rejected";
				return new(SourceAvailability.Unavailable, [], reasonCode);
			}

			await response.Content.LoadIntoBufferAsync(MaximumResponseBytes, cancellationToken);
			await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
			using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
			if (document.RootElement.ValueKind != JsonValueKind.Object ||
				document.RootElement.TryGetProperty("data", out JsonElement items) == false || items.ValueKind != JsonValueKind.Array)
			{
				return new(SourceAvailability.Unavailable, [], "invalid_source_response");
			}

			DateTime observedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
			var games = new List<GameData>();
			var seenIds = new HashSet<long>();
			foreach (JsonElement item in items.EnumerateArray())
			{
				// Restricted universes can be returned as an id=0 placeholder. Keep them unknown,
				// eligible for a later bounded recheck, without manufacturing metadata or zeroes.
				if (forScanning && item.ValueKind == JsonValueKind.Object
					&& item.TryGetProperty("isContentRestricted", out JsonElement unavailable)
					&& unavailable.ValueKind == JsonValueKind.True)
				{
					continue;
				}
				if (item.ValueKind != JsonValueKind.Object || TryGetPositiveId(item, "id", out long id) == false ||
					requestedIds.Contains(id) == false || seenIds.Add(id) == false ||
					item.TryGetProperty("isContentRestricted", out JsonElement restricted) && restricted.ValueKind == JsonValueKind.True ||
					GetString(item, "name") is not { Length: > 0 } name || string.IsNullOrWhiteSpace(name))
				{
					if (forScanning)
					{
						return new(SourceAvailability.Unavailable, [], "invalid_source_response");
					}
					continue;
				}

				string? developerName = item.TryGetProperty("creator", out JsonElement creator) && creator.ValueKind == JsonValueKind.Object
					? GetString(creator, "name") : null;
				string? creatorType = creator.ValueKind == JsonValueKind.Object ? GetString(creator, "type") : null;
				long? creatorId = creator.ValueKind == JsonValueKind.Object && creatorType is "User" or "Group"
					&& TryGetPositiveId(creator, "id", out long ownerId) ? ownerId : null;
				if (creatorId is null)
				{
					creatorType = null;
				}
				long? rootPlaceId = TryGetPositiveId(item, "rootPlaceId", out long placeId) ? placeId : null;
				string? description = GetString(item, "description");
				// Never persist an arbitrarily large provider payload as text metadata.
				if (description is { Length: > 4096 } || description?.Contains('\0') == true) { description = null; }
				games.Add(new GameData(id, name, developerName, rootPlaceId, description, GetUtcDate(item, "created"), GetUtcDate(item, "updated"),
					GetCount(item, "visits"), GetCount(item, "playing"), GetCount(item, "favoritedCount"), observedAtUtc, endpoint.AbsoluteUri,
					creatorId, creatorType));
			}

			return !forScanning && games.Count == 0 && items.GetArrayLength() > 0
				? new(SourceAvailability.Unavailable, [], "invalid_source_response")
				: new(SourceAvailability.Available, games, null);
		}

		return new(SourceAvailability.Unavailable, [], "source_temporarily_unavailable");
	}

	private async Task<IReadOnlyDictionary<long, IconData>> ReadIconsAsync(long[] ids, CancellationToken cancellationToken)
	{
		var icons = new Dictionary<long, IconData>();
		using var timeout = new CancellationTokenSource(s_iconTimeout, _timeProvider);
		using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
		try
		{
			foreach (long[] chunk in ids.Chunk(BatchSize))
			{
				string query = string.Join(',', chunk.Select(id => id.ToString(CultureInfo.InvariantCulture)));
				var endpoint = new Uri($"https://thumbnails.roblox.com/v1/games/icons?universeIds={query}&size=150x150&format=Png&isCircular=false");
				using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
				request.Headers.Accept.ParseAdd("application/json");
				using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, operation.Token);
				if (response.IsSuccessStatusCode == false)
				{
					continue;
				}
				await response.Content.LoadIntoBufferAsync(MaximumResponseBytes, operation.Token);
				await using Stream stream = await response.Content.ReadAsStreamAsync(operation.Token);
				using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: operation.Token);
				if (document.RootElement.ValueKind != JsonValueKind.Object
					|| document.RootElement.TryGetProperty("data", out JsonElement rows) == false || rows.ValueKind != JsonValueKind.Array
					|| rows.GetArrayLength() > chunk.Length)
				{
					continue;
				}
				var requested = chunk.ToHashSet();
				var seen = new HashSet<long>();
				foreach (JsonElement row in rows.EnumerateArray())
				{
					if (row.ValueKind != JsonValueKind.Object || TryGetPositiveId(row, "targetId", out long id) == false
						|| requested.Contains(id) == false)
					{
						continue;
					}
					if (seen.Add(id) == false)
					{
						icons.Remove(id);
						continue;
					}
					if (GetString(row, "state") != "Completed" || GetString(row, "imageUrl") is not { Length: > 0 and <= 2048 } url || url.Any(char.IsControl)
						|| Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) == false || uri.Scheme != Uri.UriSchemeHttps
						|| uri.IsDefaultPort == false || uri.UserInfo.Length != 0
						|| (uri.Host == "rbxcdn.com" || uri.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase)) == false)
					{
						continue;
					}
					icons[id] = new(url, _timeProvider.GetUtcNow().UtcDateTime, endpoint.AbsoluteUri);
				}
			}
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
		{
			// An unavailable optional icon does not discard valid official game metadata.
		}
		catch (Exception exception) when (exception is HttpRequestException or JsonException or RobloxSharedBudgetDeferredException)
		{
			// Preserve unknown icon state; the shared egress handler still enforces its budget/cooldown.
		}
		return icons;
	}

	private void AddObservation(GameData game, string metricKey, string field, decimal? value, string unitScale,
		string measurement, ICollection<ObservationDto> observations)
	{
		if (value is null)
		{
			return;
		}

		string provenance = JsonSerializer.Serialize(new { url = game.Endpoint, field, measurement, actualValue = value.Value });
		observations.Add(new ObservationDto(SourceId, game.Id.ToString(CultureInfo.InvariantCulture), "game", metricKey,
			value.Value, unitScale, game.ObservedAtUtc, game.ObservedAtUtc, game.ObservedAtUtc, game.ObservedAtUtc,
			null, null, "observed", provenance, AdapterVersion));
	}

	private static bool TryParseIds(IReadOnlyList<string>? values, out long[] ids)
	{
		ids = [];
		if (values is null || values.Count is 0 or > MaximumEntityIds)
		{
			return false;
		}

		var parsedIds = new HashSet<long>();
		foreach (string value in values)
		{
			if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long id) == false || id <= 0)
			{
				return false;
			}

			parsedIds.Add(id);
		}

		ids = parsedIds.Order().ToArray();
		return true;
	}

	private static bool TryGetPositiveId(JsonElement item, string propertyName, out long id)
	{
		id = 0;
		return item.TryGetProperty(propertyName, out JsonElement property) && property.ValueKind == JsonValueKind.Number &&
			property.TryGetInt64(out id) && id > 0;
	}

	private static string? GetString(JsonElement item, string propertyName) =>
		item.TryGetProperty(propertyName, out JsonElement property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;

	private static decimal? GetCount(JsonElement item, string propertyName) =>
		item.TryGetProperty(propertyName, out JsonElement property) && property.ValueKind == JsonValueKind.Number &&
		property.TryGetDecimal(out decimal value) && value >= 0 && decimal.Truncate(value) == value ? value : null;

	private static DateTime? GetUtcDate(JsonElement item, string propertyName)
	{
		string? text = GetString(item, propertyName);
		bool hasOffset = text is { Length: >= 6 } && text[^3] == ':' && text[^6] is '+' or '-';
		return text is not null && (text.EndsWith('Z') || hasOffset) &&
			item.GetProperty(propertyName).TryGetDateTimeOffset(out DateTimeOffset value) && value.Year > 1
			? value.UtcDateTime : null;
	}

	private sealed record GameBatch(SourceAvailability Availability, IReadOnlyList<GameData> Games, string? ReasonCode, DateTime? RetryNotBeforeUtc = null);

	private sealed record GameData(long Id, string Name, string? DeveloperName, long? RootPlaceId, string? Description, DateTime? CreatedAtUtc,
		DateTime? UpdatedAtUtc, decimal? Visits, decimal? Playing, decimal? Favorites, DateTime ObservedAtUtc, string Endpoint,
		long? CreatorId, string? CreatorType);

	private sealed record IconData(string Url, DateTime ObservedAtUtc, string Provenance);
}
