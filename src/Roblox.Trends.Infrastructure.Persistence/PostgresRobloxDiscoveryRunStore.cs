using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresRobloxDiscoveryRunStore(TrendsDbContext db) : IRobloxDiscoveryRunStore
{
	// Two legacy Charts responses can each be 4 MiB; v2 caps all 16 slices at 100 games.
	// Re-serialization of JSON strings can
	// expand escaped characters, so a 2 MiB persisted bound would reject valid runs.
	// Keep an independent, bounded upper limit that covers both accepted slices.
	private const int MaximumJsonBytes = 20 * 1024 * 1024;
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

	public async Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, RobloxDiscoveryRunDto run, CancellationToken cancellationToken)
	{
		Validate(run, jobId);
		string content = JsonSerializer.Serialize(run with { PersistedAtUtc = null, ExpiresAtUtc = null }, s_json);
		if (Encoding.UTF8.GetByteCount(content) > MaximumJsonBytes)
		{
			throw new ArgumentException("Discovery result exceeds the storage bound.", nameof(run));
		}
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		if (await JobFence.LockAsync(db, jobId, leaseToken, cancellationToken) == false)
		{
			return false;
		}
		// Read the authoritative database clock after the potentially blocking fence.
		await using var clock = await PostgresCommands.CreateAsync(db, "SELECT clock_timestamp()", cancellationToken);
		DateTime now = (DateTime)(await clock.ExecuteScalarAsync(cancellationToken))!;
		var job = await db.Jobs.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.JobId == jobId, cancellationToken);
		if (job.JobType != (run.PlanVersion == 2 ? RobloxDiscoveryJobs.GenreJobType : RobloxDiscoveryJobs.JobType) || job.SourceId != "roblox" || run.CompletedAtUtc > now
			|| job.ExpiresAtUtc <= now || await db.RobloxDiscoveryRuns.IgnoreQueryFilters().AnyAsync(row => row.Id == jobId, cancellationToken))
		{
			return false;
		}
		db.RobloxDiscoveryRuns.Add(new RobloxDiscoveryRunRow
		{
			Id = jobId, Status = run.Status, StartedAtUtc = run.StartedAtUtc, CompletedAtUtc = run.CompletedAtUtc,
			UniqueGameCount = run.UniverseIds.Count, ContentJson = content,
			PersistedAtUtc = now, ExpiresAtUtc = new[] { now.AddDays(45), job.ExpiresAtUtc }.Min()
		});
		await db.SaveChangesAsync(cancellationToken);
		// The catalog import and job completion share this fenced transaction. No job is
		// committed with a missing or partially written discovery membership.
		await new PostgresDiscoveryCatalog(db).ImportChartsRunAsync(run, new[] { now.AddDays(45), job.ExpiresAtUtc }.Min(), cancellationToken);
		if (await new PostgresJobQueue(db).CompleteAsync(jobId, leaseToken, jobId, cancellationToken) == false)
		{
			return false;
		}
		await transaction.CommitAsync(cancellationToken);
		return true;
	}

	public async Task<RobloxDiscoveryRunDto?> ReadAsync(Guid runId, CancellationToken cancellationToken)
	{
		DateTime now = db.RetentionNowUtc;
		var row = await db.RobloxDiscoveryRuns.FromSqlInterpolated($"SELECT * FROM roblox_discovery_runs WHERE id = {runId} AND octet_length(content_json::text) <= {MaximumJsonBytes}")
			.AsNoTracking().SingleOrDefaultAsync(row => row.ExpiresAtUtc > now && row.PersistedAtUtc <= now, cancellationToken);
		if (row is null)
		{
			return null;
		}
		try
		{
			var run = JsonSerializer.Deserialize<RobloxDiscoveryRunDto>(row.ContentJson, s_json);
			Validate(run, row.Id);
			if (run!.Status != row.Status || ToMicroseconds(run.StartedAtUtc) != row.StartedAtUtc || ToMicroseconds(run.CompletedAtUtc) != row.CompletedAtUtc
				|| row.StartedAtUtc.Kind != DateTimeKind.Utc || row.CompletedAtUtc.Kind != DateTimeKind.Utc
				|| run.UniverseIds.Count != row.UniqueGameCount)
			{
				return null;
			}
			return run with { PersistedAtUtc = row.PersistedAtUtc, ExpiresAtUtc = row.ExpiresAtUtc };
		}
		catch (Exception exception) when (exception is JsonException or ArgumentException)
		{
			return null;
		}
	}

	public async Task<PagedResult<RobloxDiscoveryRunSummaryDto>> ListAsync(PageQuery query, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(query);
		if (query.IsValid == false)
		{
			throw new ArgumentOutOfRangeException(nameof(query));
		}
		DateTime now = db.RetentionNowUtc;
		var rows = db.RobloxDiscoveryRuns.AsNoTracking().Where(row => row.ExpiresAtUtc > now && row.PersistedAtUtc <= now);
		long count = await rows.LongCountAsync(cancellationToken);
		var items = await rows.OrderByDescending(row => row.CompletedAtUtc).ThenBy(row => row.Id)
			.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
			.Select(row => new RobloxDiscoveryRunSummaryDto(row.Id, row.Status, row.StartedAtUtc, row.CompletedAtUtc,
				row.UniqueGameCount, row.PersistedAtUtc, row.ExpiresAtUtc)).ToArrayAsync(cancellationToken);
		return new(items, query.Page, query.PageSize, count);
	}

	private static DateTime ToMicroseconds(DateTime value) => new(value.Ticks / 10 * 10, value.Kind);

	private static bool ValidFilters(string? filters)
	{
		if (filters is null) return false;
		var values = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (string part in filters.Split(','))
		{
			string[] pair = part.Trim().Split('=');
			if (pair.Length != 2 || values.TryAdd(pair[0].Trim(), pair[1].Trim()) == false) return false;
		}
		return values.Keys.All(key => key is "device" or "country" or "age")
			&& values.GetValueOrDefault("device") == "all" && values.GetValueOrDefault("country") == "all"
			&& (values.TryGetValue("age", out string? age) == false || age == "all");
	}

	private static void Validate(RobloxDiscoveryRunDto? run, Guid jobId)
	{
		if (run is null || jobId == Guid.Empty || run.Id != jobId || run.SourceId != "roblox" ||
			run.AdapterVersion is not ("roblox-charts-v1.0" or "roblox-charts-v1.1")
			|| run.Country != "all" || run.Device != "all" || run.StartedAtUtc.Kind != DateTimeKind.Utc || run.CompletedAtUtc.Kind != DateTimeKind.Utc
			|| run.StartedAtUtc > run.CompletedAtUtc || run.Status is not ("completed" or "partial" or "unavailable")
			|| run.Charts is null || run.UniverseIds is null || run.UniverseIds.Count > 2000
			|| run.UniverseIds.Any(id => id <= 0) || run.UniverseIds.Distinct().Count() != run.UniverseIds.Count)
		{
			throw new ArgumentException("Invalid discovery run identity, context, bounds or UTC timestamps.", nameof(run));
		}
		bool isV2 = run.PlanVersion == 2;
		if (run.AdapterVersion != (isV2 ? "roblox-charts-v1.1" : "roblox-charts-v1.0"))
			throw new ArgumentException("Discovery adapter version and plan do not match.", nameof(run));
		if (isV2 ? (run.CatalogVersion != RobloxGenreCatalog.Version || run.Charts.Count != RobloxGenreCatalog.MaximumSorts ||
				run.CatalogAudit is null || run.CatalogAudit.Status is not ("complete" or "partial") ||
				run.CatalogAudit.ReasonCode?.Length > 128 || run.CatalogAudit.Pages is < 0 or > 8 ||
				run.CatalogAudit.SortsObserved is < 0 or > 256 || run.CatalogAudit.FetchedAtUtc.Kind != DateTimeKind.Utc ||
				run.CatalogAudit.FetchedAtUtc < run.StartedAtUtc || run.CatalogAudit.FetchedAtUtc > run.CompletedAtUtc ||
				run.CatalogAudit.ConfirmedSortIds is null ||
				run.CatalogAudit.ConfirmedSortIds.Count != run.CatalogAudit.ConfirmedSortIds.Distinct().Count() ||
				run.CatalogAudit.ConfirmedSortIds.Count > run.CatalogAudit.SortsObserved ||
				run.CatalogAudit.ConfirmedSortIds.Any(id => !RobloxGenreCatalog.Sorts.Any(sort => sort.SortId == id)) ||
				run.CatalogAudit.Status == "complete" && (run.CatalogAudit.ReasonCode is not null ||
					RobloxGenreCatalog.Sorts.Any(sort => sort.Kind == "genre" && !run.CatalogAudit.ConfirmedSortIds.Contains(sort.SortId))) ||
				run.CatalogAudit.Status == "partial" && string.IsNullOrWhiteSpace(run.CatalogAudit.ReasonCode))
			: (run.PlanVersion is not null || run.CatalogVersion is not null || run.CatalogAudit is not null || run.Charts.Count != 2))
		{
			throw new ArgumentException("Invalid discovery plan or catalog evidence.", nameof(run));
		}
		var expected = new HashSet<string>(isV2 ? RobloxGenreCatalog.Sorts.Select(sort => sort.SortId)
			: new[] { "top-trending", "up-and-coming" }, StringComparer.Ordinal);
		foreach (var chart in run.Charts)
		{
			var descriptor = chart is null ? null : RobloxGenreCatalog.Sorts.FirstOrDefault(sort => sort.SortId == chart.SortId);
			if (chart is null || (isV2 && (descriptor is null || chart.Kind != descriptor.Kind || chart.SortGenre != descriptor.Genre)) ||
				(!isV2 && (chart.Kind is not null || chart.SortGenre is not null)) ||
				expected.Remove(chart.SortId) == false || chart.Status is not ("available" or "partial" or "unavailable")
				|| chart.Coverage is not ("returned_slice_no_pagination" or "bounded_partial" or "unknown") || chart.CanConfirmAbsence
				|| chart.Games is null || chart.Games.Count > (isV2 ? RobloxGenreCatalog.MaximumNewGamesPerSort : 1000) || chart.PageCount is < 0 or > 1
				|| chart.DisplayName?.Length > 512 || chart.ReasonCode?.Length > 128 || chart.AppliedFilters?.Length > 2048
				|| chart.ContinuationToken?.Length > 512 || chart.Endpoint is null || chart.Endpoint.Length > 2048
				|| Uri.TryCreate(chart.Endpoint, UriKind.Absolute, out var endpoint) == false || endpoint.Scheme != "https"
				|| endpoint.Host != "apis.roblox.com" || endpoint.AbsolutePath != "/explore-api/v1/get-sort-content"
				|| chart.FetchedAtUtc is { } fetched && (fetched.Kind != DateTimeKind.Utc || fetched < run.StartedAtUtc || fetched > run.CompletedAtUtc)
				|| chart.Games.Any(game => game is null || game.UniverseId <= 0 || game.RootPlaceId is <= 0 || game.Position is < 1 or > 10000
					|| string.IsNullOrWhiteSpace(game.Name) || game.Name.Length > 512 || game.Genre?.Length > 512 || game.GenreL2?.Length > 512 || game.PlayerCount is < 0 || game.UpVotes is < 0 || game.DownVotes is < 0)
				|| chart.Games.Select(game => game.UniverseId).Distinct().Count() != chart.Games.Count
				|| chart.Games.Select(game => game.Position).Distinct().Count() != chart.Games.Count
				|| chart.Status == "available" && (chart.Coverage != "returned_slice_no_pagination" || chart.ReasonCode is not null
					|| chart.FetchedAtUtc is null || chart.PageCount != 1 || ValidFilters(chart.AppliedFilters) == false)
				|| chart.Status == "partial" && (chart.Coverage != "bounded_partial" || string.IsNullOrWhiteSpace(chart.ReasonCode)
					|| chart.FetchedAtUtc is null || chart.PageCount != 1 || ValidFilters(chart.AppliedFilters) == false)
				|| chart.Status == "unavailable" && (chart.Games.Count != 0 || chart.PageCount != 0
					|| string.IsNullOrWhiteSpace(chart.ReasonCode) || chart.Coverage == "returned_slice_no_pagination"))
			{
				throw new ArgumentException("Invalid discovery chart context, coverage or candidates.", nameof(run));
			}
		}
		if (run.Charts.SelectMany(chart => chart.Games).Select(game => game.UniverseId).Distinct().Order().SequenceEqual(run.UniverseIds.Order()) == false
			|| run.Status != (run.Charts.All(chart => chart.Status == "available") && (!isV2 || run.CatalogAudit!.Status == "complete") ? "completed" :
				run.Charts.Any(chart => chart.Status == "available" || chart.Games.Count > 0) ? "partial" : "unavailable"))
		{
			throw new ArgumentException("Discovery union or status does not match its charts.", nameof(run));
		}
	}
}


