using System.Net;
using System.Text.Json;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>Reads bounded public Charts slices; a returned slice never proves absence.</summary>
public sealed class RobloxChartsSourceAdapter(HttpClient httpClient, TimeProvider timeProvider) : IRobloxChartsSource
{
	private const int MaximumResponseBytes = 4 * 1024 * 1024;
	private readonly SemaphoreSlim _gate = new(1, 1);
	private static readonly string[] s_sortIds = ["top-trending", "up-and-coming"];

	public async Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid runId, CancellationToken cancellationToken)
	{
		if (runId == Guid.Empty) throw new ArgumentException("Run ID is required.", nameof(runId));
		await _gate.WaitAsync(cancellationToken);
		try
		{
			DateTime started = timeProvider.GetUtcNow().UtcDateTime;
			string session = Guid.NewGuid().ToString("D");
			var charts = new List<RobloxDiscoveryChartDto>();
			foreach (string sortId in s_sortIds)
			{
				if (charts.Count > 0) await Task.Delay(TimeSpan.FromMilliseconds(200), timeProvider, cancellationToken);
				charts.Add(await ReadChartAsync(sortId, session, cancellationToken));
			}
			string status = charts.All(chart => chart.Status == "available") ? "completed" :
				charts.Any(chart => chart.Status == "available" || chart.Games.Count > 0) ? "partial" : "unavailable";
			return new(runId, "roblox", "roblox-charts-v1.0", "all", "all", started,
				timeProvider.GetUtcNow().UtcDateTime, status, charts,
				charts.SelectMany(chart => chart.Games).Select(game => game.UniverseId).Distinct().Order().ToArray());
		}
		finally { _gate.Release(); }
	}

	private async Task<RobloxDiscoveryChartDto> ReadChartAsync(string sortId, string session, CancellationToken cancellationToken)
	{
		string endpoint = $"https://apis.roblox.com/explore-api/v1/get-sort-content?sortId={sortId}&sessionId={session}&country=all&device=all";
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30), timeProvider);
		using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
		try
		{
			for (int attempt = 0; attempt < 3; attempt++)
			{
				using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
				request.Options.Set(RobloxChartsRequestOptions.FailFastOnLongRateLimit, true);
				using HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, operation.Token);
				if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
				{
					string reason = response.StatusCode == HttpStatusCode.TooManyRequests ? "rate_limited" : "provider_unavailable";
					TimeSpan delay = response.Headers.RetryAfter?.Delta ??
						(response.Headers.RetryAfter?.Date - timeProvider.GetUtcNow()) ?? TimeSpan.FromMilliseconds(250 * (attempt + 1));
					if (attempt == 2 || delay > TimeSpan.FromSeconds(2)) return Failed(reason);
					await Task.Delay(delay < TimeSpan.Zero ? TimeSpan.Zero : delay, timeProvider, operation.Token);
					continue;
				}
				if (!response.IsSuccessStatusCode) return Failed("provider_http_error");
				if (response.Content.Headers.ContentLength > MaximumResponseBytes) return Failed("response_too_large");
				await using Stream stream = await response.Content.ReadAsStreamAsync(operation.Token);
				using var buffer = new MemoryStream();
				byte[] chunk = new byte[16384];
				int read;
				while ((read = await stream.ReadAsync(chunk, operation.Token)) > 0)
				{
					if (buffer.Length + read > MaximumResponseBytes) return Failed("response_too_large");
					buffer.Write(chunk, 0, read);
				}
				using JsonDocument document = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
				return Parse(document.RootElement, sortId, endpoint, timeProvider.GetUtcNow().UtcDateTime);
			}
			return Failed("provider_unavailable");
		}
		catch (RobloxChartsRateLimitDeferredException) { return Failed("rate_limited"); }
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return Failed("provider_timeout"); }
		catch (HttpRequestException) { return Failed("provider_network_error"); }
		catch (IOException) { return Failed("provider_network_error"); }
		catch (JsonException) { return Failed("invalid_json"); }

		RobloxDiscoveryChartDto Failed(string reason) => new(sortId, null, "unavailable", "unknown", reason,
			null, null, endpoint, 0, null, false, []);
	}

	private static RobloxDiscoveryChartDto Parse(JsonElement root, string sortId, string endpoint, DateTime fetchedAt)
	{
		string? filters = Text(root, "appliedFilters", 512);
		string? title = Text(root, "sortDisplayName", 512) ?? Text(root, "displayName", 512);
		string? reason = null;
		var games = new List<RobloxDiscoveryGameDto>();
		if (Text(root, "sortId", 128) != sortId) return Invalid("sort_identity_mismatch");
		if (root.TryGetProperty("contentType", out JsonElement contentType) &&
			(contentType.ValueKind != JsonValueKind.String || contentType.GetString() != "Games")) return Invalid("content_type_invalid");
		if (!ValidFilters(filters)) return Invalid("context_mismatch");
		if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("games", out JsonElement entries) || entries.ValueKind != JsonValueKind.Array)
			return Invalid("games_missing_or_invalid");
		var ids = new HashSet<long>();
		int position = 0;
		foreach (JsonElement entry in entries.EnumerateArray())
		{
			position++;
			if (position > 1000) { reason = "game_limit_reached"; break; }
			long? id = Number(entry, "universeId", ref reason);
			long? place = Number(entry, "rootPlaceId", ref reason);
			string? name = Text(entry, "name", 512);
			if (id is null or <= 0 || place is <= 0 || string.IsNullOrWhiteSpace(name)) { reason ??= "malformed_game"; continue; }
			if (!ids.Add(id.Value)) { reason ??= "duplicate_game"; continue; }
			long? players = Number(entry, "playerCount", ref reason);
			long? upVotes = Number(entry, "totalUpVotes", ref reason);
			long? downVotes = Number(entry, "totalDownVotes", ref reason);
			string? genre = Text(entry, "genreL1", 512);
			if (genre is null && entry.TryGetProperty("genreL1", out JsonElement genreValue) && genreValue.ValueKind != JsonValueKind.Null)
				reason ??= "invalid_optional_value";
			bool? sponsored = null;
			if (entry.TryGetProperty("isSponsored", out JsonElement sponsor) && sponsor.ValueKind != JsonValueKind.Null)
			{
				if (sponsor.ValueKind is JsonValueKind.True or JsonValueKind.False) sponsored = sponsor.GetBoolean();
				else reason ??= "invalid_optional_value";
			}
			games.Add(new(id.Value, place, position, name, players, upVotes, downVotes, genre, sponsored));
		}
		string? continuation = null;
		foreach (string key in new[] { "nextPageToken", "nextPageCursor", "continuationToken" })
		{
			if (!root.TryGetProperty(key, out JsonElement token) || token.ValueKind == JsonValueKind.Null) continue;
			if (token.ValueKind == JsonValueKind.String && token.GetString() == "") continue;
			continuation = token.ValueKind == JsonValueKind.String ? token.GetString() : null;
			if (continuation?.Length > 512) continuation = continuation[..512];
			reason = "continuation_not_supported";
			break;
		}
		return new(sortId, title, reason is null ? "available" : "partial",
			reason is null ? "returned_slice_no_pagination" : "bounded_partial", reason, filters, fetchedAt, endpoint, 1, continuation, false, games);

		RobloxDiscoveryChartDto Invalid(string code) => new(sortId, title, "unavailable", "bounded_partial", code,
			filters, fetchedAt, endpoint, 0, null, false, []);
	}

	private static string? Text(JsonElement item, string key, int maximumLength) =>
		item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out JsonElement value) &&
		value.ValueKind == JsonValueKind.String && value.GetString() is string text && text.Length <= maximumLength ? text : null;

	private static long? Number(JsonElement item, string key, ref string? reason)
	{
		if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(key, out JsonElement value) || value.ValueKind == JsonValueKind.Null) return null;
		if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) && number >= 0) return number;
		reason ??= "invalid_optional_value";
		return null;
	}

	private static bool ValidFilters(string? filters)
	{
		if (filters is null) return false;
		var values = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (string part in filters.Split(','))
		{
			string[] pair = part.Trim().Split('=');
			if (pair.Length != 2 || !values.TryAdd(pair[0].Trim(), pair[1].Trim())) return false;
		}
		if (values.Keys.Any(key => key is not ("device" or "country" or "age"))) return false;
		return values.GetValueOrDefault("device") == "all" && values.GetValueOrDefault("country") == "all" &&
			(!values.TryGetValue("age", out string? age) || age == "all");
	}
}
