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

	public Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid runId, CancellationToken cancellationToken) =>
		DiscoverAsync(runId, RobloxDiscoveryPlan.Legacy, cancellationToken);

	public async Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid runId, RobloxDiscoveryPlan plan, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(plan);
		if (plan.Version == 2)
		{
			if (plan.CatalogVersion != RobloxGenreCatalog.Version) throw new ArgumentException("Unsupported catalog version.", nameof(plan));
			RobloxGenreCatalog.ValidatePlan(plan.SortIds);
		}
		else if (plan.Version != 1 || !plan.SortIds.SequenceEqual(s_sortIds)) throw new ArgumentException("Unsupported discovery plan.", nameof(plan));
		if (runId == Guid.Empty) throw new ArgumentException("Run ID is required.", nameof(runId));
		await _gate.WaitAsync(cancellationToken);
		try
		{
			DateTime started = timeProvider.GetUtcNow().UtcDateTime;
			string session = Guid.NewGuid().ToString("D");
			var charts = new List<RobloxDiscoveryChartDto>();
			using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3), timeProvider);
			using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
			RobloxDiscoveryCatalogAuditDto? audit = null;
			if (plan.Version == 2)
			{
				audit = await ReadCatalogAsync(session, linked.Token, cancellationToken);
			}
			foreach (string sortId in plan.SortIds)
			{
				var descriptor = RobloxGenreCatalog.Sorts.FirstOrDefault(sort => sort.SortId == sortId);
				if (deadline.IsCancellationRequested)
				{
					charts.Add(FailedChart(sortId, session, "run_deadline_reached") with { Kind = plan.Version == 2 ? descriptor?.Kind : null, SortGenre = plan.Version == 2 ? descriptor?.Genre : null });
					continue;
				}
				try
				{
					if (charts.Count > 0) await Task.Delay(TimeSpan.FromMilliseconds(200), timeProvider, linked.Token);
					var chart = await ReadChartAsync(sortId, session, plan.Version == 2 ? RobloxGenreCatalog.MaximumNewGamesPerSort : 1000, linked.Token);
					charts.Add(chart with { Kind = plan.Version == 2 ? descriptor?.Kind : null, SortGenre = plan.Version == 2 ? descriptor?.Genre : null });
				}
				catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
				{
					charts.Add(FailedChart(sortId, session, "run_deadline_reached") with { Kind = plan.Version == 2 ? descriptor?.Kind : null, SortGenre = plan.Version == 2 ? descriptor?.Genre : null });
				}
			}
			string status = charts.All(chart => chart.Status == "available") && (audit is null || audit.Status == "complete") ? "completed" :
				charts.Any(chart => chart.Status == "available" || chart.Games.Count > 0) ? "partial" : "unavailable";
			return new(runId, "roblox", plan.Version == 2 ? "roblox-charts-v1.1" : "roblox-charts-v1.0", "all", "all", started,
				timeProvider.GetUtcNow().UtcDateTime, status, charts,
				charts.SelectMany(chart => chart.Games).Select(game => game.UniverseId).Distinct().Order().ToArray(),
				null, null, plan.Version == 2 ? 2 : null, plan.Version == 2 ? plan.CatalogVersion : null, audit);
		}
		finally { _gate.Release(); }
	}

	private async Task<RobloxDiscoveryChartDto> ReadChartAsync(string sortId, string session, int gameLimit, CancellationToken cancellationToken)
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
				return Parse(document.RootElement, sortId, endpoint, timeProvider.GetUtcNow().UtcDateTime, gameLimit);
			}
			return Failed("provider_unavailable");
		}
		catch (RobloxSharedBudgetDeferredException exception) when (exception.ReasonCode == "shared_rate_limited") { throw; }
		catch (RobloxChartsRateLimitDeferredException) { return Failed("rate_limited"); }
        catch (RobloxSharedBudgetDeferredException exception) { return Failed(exception.ReasonCode); }
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return Failed("provider_timeout"); }
		catch (HttpRequestException) { return Failed("provider_network_error"); }
		catch (IOException) { return Failed("provider_network_error"); }
		catch (JsonException) { return Failed("invalid_json"); }

		RobloxDiscoveryChartDto Failed(string reason) => new(sortId, null, "unavailable", "unknown", reason,
			null, null, endpoint, 0, null, false, []);
	}

	private static RobloxDiscoveryChartDto Parse(JsonElement root, string sortId, string endpoint, DateTime fetchedAt, int gameLimit)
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
			if (position > gameLimit) { reason = "game_limit_reached"; break; }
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
			games.Add(new(id.Value, place, position, name, players, upVotes, downVotes, genre, sponsored, Text(entry, "genreL2", 512)));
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

	private static RobloxDiscoveryChartDto FailedChart(string sortId, string session, string reason) =>
		new(sortId, null, "unavailable", "unknown", reason, null, null,
			$"https://apis.roblox.com/explore-api/v1/get-sort-content?sortId={sortId}&sessionId={session}&country=all&device=all",
			0, null, false, []);

	private async Task<HttpResponseMessage> SendCatalogRequestAsync(string endpoint, CancellationToken token)
	{
		for (int attempt = 0; attempt < 3; attempt++)
		{
			using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
			request.Options.Set(RobloxChartsRequestOptions.FailFastOnLongRateLimit, true);
			HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
			if (response.StatusCode != HttpStatusCode.TooManyRequests && (int)response.StatusCode < 500) return response;
			TimeSpan wait = response.Headers.RetryAfter?.Delta ??
				(response.Headers.RetryAfter?.Date - timeProvider.GetUtcNow()) ?? TimeSpan.FromMilliseconds(250 * (attempt + 1));
			if (attempt == 2 || wait > TimeSpan.FromSeconds(2)) return response;
			response.Dispose();
			await Task.Delay(wait < TimeSpan.Zero ? TimeSpan.Zero : wait, timeProvider, token);
		}
		throw new InvalidOperationException("Unreachable catalog attempt state.");
	}

	/// <summary>Read an independently paged, bounded, advisory catalog; never execute unapproved sort IDs.</summary>
	private async Task<RobloxDiscoveryCatalogAuditDto> ReadCatalogAsync(string session, CancellationToken token, CancellationToken caller)
	{
		var seen = new HashSet<string>(StringComparer.Ordinal);
		var tokens = new HashSet<string>(StringComparer.Ordinal);
		string? next = null;
		int pages = 0;
		string? failure = null;
		try
		{
			while (pages < 8)
			{
				string endpoint = $"https://apis.roblox.com/explore-api/v1/get-sorts?sessionId={session}&country=all&device=all" +
					(next is null ? "" : "&sortsPageToken=" + Uri.EscapeDataString(next));
				using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20), timeProvider);
				using var operation = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
				using HttpResponseMessage response = await SendCatalogRequestAsync(endpoint, operation.Token);
				if (!response.IsSuccessStatusCode)
				{
					failure = response.StatusCode == HttpStatusCode.TooManyRequests ? "catalog_rate_limited" : "catalog_http_error";
					break;
				}
				if (response.Content.Headers.ContentLength > MaximumResponseBytes) { failure = "catalog_response_too_large"; break; }
				await using Stream input = await response.Content.ReadAsStreamAsync(operation.Token);
				using var buffer = new MemoryStream();
				byte[] chunk = new byte[16384];
				int size;
				while ((size = await input.ReadAsync(chunk, operation.Token)) > 0)
				{
					if (buffer.Length + size > MaximumResponseBytes) { failure = "catalog_response_too_large"; break; }
					buffer.Write(chunk, 0, size);
				}
				if (failure is not null) break;
				using JsonDocument document = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
				JsonElement root = document.RootElement;
				string? applied = Text(root, "appliedFilters", 512);
				if (applied is not null && !ValidFilters(applied)) { failure = "catalog_context_mismatch"; break; }
				if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("sorts", out var sorts) || sorts.ValueKind != JsonValueKind.Array)
				{
					failure = "catalog_schema_invalid";
					break;
				}
				foreach (JsonElement entry in sorts.EnumerateArray())
				{
					string? id = Text(entry, "sortId", 128);
					if (id is null) { failure = "catalog_sort_invalid"; break; }
					if (seen.Contains(id)) { failure = "catalog_duplicate_sort"; break; }
					// Do not include the overflowing entry: the run store accepts at most 256 observed sorts.
					if (seen.Count == 256) { failure = "catalog_sort_limit_reached"; break; }
					seen.Add(id);
				}
				pages++;
				if (failure is not null) break;
				if (!root.TryGetProperty("nextSortsPageToken", out JsonElement continuation) || continuation.ValueKind == JsonValueKind.Null ||
					continuation.ValueKind == JsonValueKind.String && continuation.GetString() == "") { next = null; break; }
				if (continuation.ValueKind != JsonValueKind.String || continuation.GetString() is not string value ||
					value.Length > 512 || !tokens.Add(value)) { failure = "catalog_continuation_invalid"; break; }
				next = value;
				await Task.Delay(TimeSpan.FromMilliseconds(200), timeProvider, token);
			}
			if (next is not null && failure is null) failure = "catalog_page_limit_reached";
		}
		catch (RobloxSharedBudgetDeferredException exception) when (exception.ReasonCode == "shared_rate_limited") { throw; }
		catch (RobloxChartsRateLimitDeferredException) { failure = "catalog_rate_limited"; }
        catch (RobloxSharedBudgetDeferredException exception) { failure = exception.ReasonCode; }
		catch (OperationCanceledException) when (!caller.IsCancellationRequested) { failure = "catalog_timeout"; }
		catch (HttpRequestException) { failure = "catalog_network_error"; }
		catch (IOException) { failure = "catalog_network_error"; }
		catch (JsonException) { failure = "catalog_invalid_json"; }
		string[] confirmed = RobloxGenreCatalog.Sorts.Select(sort => sort.SortId).Where(seen.Contains).ToArray();
		if (failure is null && RobloxGenreCatalog.Sorts.Any(sort => sort.Kind == "genre" && !seen.Contains(sort.SortId)))
			failure = "catalog_target_sorts_missing";
		return new(failure is null ? "complete" : "partial", failure, timeProvider.GetUtcNow().UtcDateTime, pages, seen.Count, confirmed);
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
