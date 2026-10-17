using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresGoogleTrendsImports(TrendsDbContext db, IGoogleTrendsCsvParser parser, TimeProvider timeProvider) : IGoogleTrendsImports
{
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

	public async Task<BackendResult<GoogleTrendsImportResultDto>> ImportAsync(GoogleTrendsImportRequestDto request, CancellationToken cancellationToken)
	{
		BackendResult<ParsedGoogleTrendsImport> parsed = parser.Parse(request, timeProvider.GetUtcNow().UtcDateTime);
		if (parsed.Value is null)
		{
			return BackendResult<GoogleTrendsImportResultDto>.Invalid(parsed.ErrorCode ?? "invalid_search_import");
		}
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		long[] ids = parsed.Value.Series.Select(series => series.UniverseId).Distinct().Order().ToArray();
		// Every import uses the same lock order: game incarnations, then the requested import identity.
		await using (var parents = await PostgresCommands.CreateAsync(db,
			"SELECT universe_id FROM games WHERE universe_id = ANY(@ids) ORDER BY universe_id FOR UPDATE", cancellationToken, ("ids", ids)))
		{
			await using var reader = await parents.ExecuteReaderAsync(cancellationToken);
			while (await reader.ReadAsync(cancellationToken)) { }
		}
		long lockKey = BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes("search_import:" + request.ImportId.ToString("D"))), 0);
		await using (var identity = await PostgresCommands.CreateAsync(db, "SELECT pg_advisory_xact_lock(@key)", cancellationToken, ("key", lockKey)))
		{
			await identity.ExecuteNonQueryAsync(cancellationToken);
		}
		DateTime now = await DatabaseNowAsync(cancellationToken);
		parsed = parser.Parse(request, now);
		if (parsed.Value is null)
		{
			return BackendResult<GoogleTrendsImportResultDto>.Invalid(parsed.ErrorCode ?? "invalid_search_import");
		}
		SearchImportRow? existing = await db.SearchImports.IgnoreQueryFilters().AsNoTracking()
			.SingleOrDefaultAsync(row => row.Id == request.ImportId, cancellationToken);
		if (existing is not null)
		{
			if (existing.ExpiresAtUtc <= now || existing.PersistedAtUtc > now)
			{
				return BackendResult<GoogleTrendsImportResultDto>.Conflict("import_expired");
			}
			if (existing.PayloadHash != parsed.Value.PayloadHash)
			{
				return BackendResult<GoogleTrendsImportResultDto>.Conflict("import_identity_conflict");
			}
			await transaction.CommitAsync(cancellationToken);
			return BackendResult<GoogleTrendsImportResultDto>.Success(new(false, ToDto(existing)));
		}
		GameRow[] games = await db.Games.IgnoreQueryFilters().AsNoTracking()
			.Where(row => ids.Contains(row.UniverseId) && row.ExpiresAtUtc > now && row.PersistedAtUtc <= now).ToArrayAsync(cancellationToken);
		if (games.Length != ids.Length)
		{
			return BackendResult<GoogleTrendsImportResultDto>.NotFound();
		}
		DateTime expiry = games.Select(game => game.ExpiresAtUtc).Append(now.AddDays(45)).Min();
		var gameTimes = games.ToDictionary(game => game.UniverseId, game => game.PersistedAtUtc);
		GoogleTrendsImportSeriesDto[] series = parsed.Value.Series.Select(item => item with { GamePersistedAtUtc = gameTimes[item.UniverseId] }).ToArray();
		var result = new GoogleTrendsImportDto(request.ImportId, "google_trends", "manual_reported", "google_trends_web_relative_interest_v1",
			parsed.Value.ContextHash, parsed.Value.RawCsvSha256, request.SourceUrl, request.ExportedAtUtc, request.ImportedBy,
			parsed.Value.Context, series, now, expiry);
		var row = new SearchImportRow
		{
			Id = request.ImportId, PayloadHash = parsed.Value.PayloadHash, ContextHash = parsed.Value.ContextHash,
			RawCsvSha256 = parsed.Value.RawCsvSha256, RawCsv = request.CsvText, ContentJson = JsonSerializer.Serialize(result, s_json),
			SeriesCount = series.Length, PointCount = series.Sum(item => item.Points.Count), PersistedAtUtc = now, ExpiresAtUtc = expiry
		};
		db.SearchImports.Add(row);
		await db.SaveChangesAsync(cancellationToken);
		await transaction.CommitAsync(cancellationToken);
		return BackendResult<GoogleTrendsImportResultDto>.Success(new(true, result));
	}

	public async Task<BackendResult<GoogleTrendsImportDto>> GetAsync(Guid id, CancellationToken cancellationToken)
	{
		DateTime now = timeProvider.GetUtcNow().UtcDateTime;
		SearchImportRow? row = await db.SearchImports.IgnoreQueryFilters().AsNoTracking()
			.SingleOrDefaultAsync(row => row.Id == id && row.ExpiresAtUtc > now && row.PersistedAtUtc <= now, cancellationToken);
		return row is null ? BackendResult<GoogleTrendsImportDto>.NotFound() : BackendResult<GoogleTrendsImportDto>.Success(ToDto(row));
	}

	public async Task<BackendResult<PagedResult<GoogleTrendsImportSummaryDto>>> ListAsync(PageQuery query, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(query);
		if (!query.IsValid)
		{
			return BackendResult<PagedResult<GoogleTrendsImportSummaryDto>>.Invalid("invalid_pagination");
		}
		DateTime now = timeProvider.GetUtcNow().UtcDateTime;
		var rows = db.SearchImports.IgnoreQueryFilters().AsNoTracking().Where(row => row.ExpiresAtUtc > now && row.PersistedAtUtc <= now);
		long count = await rows.LongCountAsync(cancellationToken);
		var page = await rows.OrderByDescending(row => row.PersistedAtUtc).ThenBy(row => row.Id)
			.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
			.Select(row => new { row.Id, row.ContextHash, row.RawCsvSha256, row.ContentJson, row.SeriesCount, row.PointCount, row.PersistedAtUtc, row.ExpiresAtUtc })
			.ToArrayAsync(cancellationToken);
		GoogleTrendsImportSummaryDto[] items = page.Select(row =>
		{
			var content = JsonSerializer.Deserialize<GoogleTrendsImportDto>(row.ContentJson, s_json)!;
			return new GoogleTrendsImportSummaryDto(row.Id, row.ContextHash, row.RawCsvSha256, content.ImportedBy,
				content.ExportedAtUtc, row.SeriesCount, row.PointCount, row.PersistedAtUtc, row.ExpiresAtUtc);
		}).ToArray();
		return BackendResult<PagedResult<GoogleTrendsImportSummaryDto>>.Success(new(items, query.Page, query.PageSize, count));
	}

	private static GoogleTrendsImportDto ToDto(SearchImportRow row) => JsonSerializer.Deserialize<GoogleTrendsImportDto>(row.ContentJson, s_json)!
		with { PersistedAtUtc = row.PersistedAtUtc, ExpiresAtUtc = row.ExpiresAtUtc };

	private async Task<DateTime> DatabaseNowAsync(CancellationToken cancellationToken)
	{
		await using var command = await PostgresCommands.CreateAsync(db, "SELECT clock_timestamp()", cancellationToken);
		return (DateTime)(await command.ExecuteScalarAsync(cancellationToken))!;
	}
}
