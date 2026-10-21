using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.Analysis;

public sealed class PostgresAnalysisInputReader(TrendsDbContext db, TimeProvider timeProvider) : IAnalysisInputReader
{
	public const int MaximumGames = 500;
	public const int MaximumObservations = 50000;
	public const int MaximumClassifications = 5000;

	public async Task<AnalysisInput> ReadAsync(AnalysisJobRequestDto request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		if (AnalysisOptions.IsSupported(request) == false)
		{
			throw new ArgumentException("analysis_options_not_supported", nameof(request));
		}

		DateTime capturedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
		DateTime startUtc = capturedAtUtc.AddDays(-AnalysisOptions.GetPeriodDays(request.PeriodPreset));
		DateTime observationStartUtc = AnalysisTemporalPolicy.GetObservationStartUtc(startUtc, capturedAtUtc);
		await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
		GoogleTrendsImportDto? searchImport = null;
		GameRow[] searchParents = [];
		int manualPointCount = 0;
		if (request.GoogleTrendsImportId is Guid importId)
		{
			(searchImport, searchParents, manualPointCount) = await ReadSearchImportAsync(importId, capturedAtUtc, cancellationToken);
		}
		IQueryable<ClassificationRow> labels = db.Classifications.IgnoreQueryFilters().AsNoTracking()
			.Where(row => row.ExpiresAtUtc > capturedAtUtc && row.PersistedAtUtc <= capturedAtUtc && row.TargetKind == "game"
				&& row.Status == "accepted" && row.EvidenceCurrent && (row.ReviewedAtUtc == null || row.ReviewedAtUtc <= capturedAtUtc));
		IQueryable<GameRow> games = db.Games.IgnoreQueryFilters().AsNoTracking()
			.Where(row => row.ExpiresAtUtc > capturedAtUtc && row.PersistedAtUtc <= capturedAtUtc);
		if (request.Filters.UniverseIds.Length > 0)
		{
			games = games.Where(row => request.Filters.UniverseIds.Contains(row.UniverseId));
		}
		if (string.IsNullOrWhiteSpace(request.Filters.Mechanic) == false)
		{
			games = games.Where(game => labels.Any(label => label.TargetId == game.UniverseId.ToString()
				&& label.LabelType == "mechanic" && label.LabelValue == request.Filters.Mechanic));
		}
		if (string.IsNullOrWhiteSpace(request.Filters.Theme) == false)
		{
			games = games.Where(game => labels.Any(label => label.TargetId == game.UniverseId.ToString()
				&& label.LabelType == "theme" && label.LabelValue == request.Filters.Theme));
		}

		GameRow[] gameRows = await games.OrderBy(game => game.UniverseId).Take(MaximumGames + 1).ToArrayAsync(cancellationToken);
		if (gameRows.Length > MaximumGames)
		{
			throw new InvalidOperationException("analysis_game_capacity_exceeded");
		}

		long[] ids = gameRows.Select(game => game.UniverseId).ToArray();
		string[] targetIds = ids.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
		ClassificationRow[] classificationLabels = await labels.Where(label => targetIds.Contains(label.TargetId)
			&& (label.LabelType == "mechanic" || label.LabelType == "theme" || label.LabelType == "social_format"
				|| label.LabelType == "owner_group" || label.LabelType == "origin_group" || label.LabelType == "anomaly_review"))
			.OrderBy(label => label.TargetId).ThenBy(label => label.LabelType)
			.ThenByDescending(label => label.ReviewedAtUtc.HasValue).ThenByDescending(label => label.ReviewedAtUtc)
			.ThenBy(label => label.LabelValue).ThenBy(label => label.Id)
			.Take(MaximumClassifications + 1).ToArrayAsync(cancellationToken);
		if (classificationLabels.Length > MaximumClassifications)
		{
			throw new InvalidOperationException("analysis_classification_capacity_exceeded");
		}
		// Preserve the database ordering used by the catalog, including its label collation.
		ClassificationRow[] selectedLabels = classificationLabels.GroupBy(label => new { label.TargetId, label.LabelType })
			.Select(group => group.First()).ToArray();
		var linkedClassifications = await (
			from link in db.Classifications.IgnoreQueryFilters().AsNoTracking()
			join entity in db.ExternalEntities.IgnoreQueryFilters().AsNoTracking() on link.TargetId equals entity.Id.ToString()
			where link.Status == "accepted" && link.EvidenceCurrent && link.TargetKind == "external_entity" && link.LabelType == "game_link"
				&& targetIds.Contains(link.LabelValue) && link.ExpiresAtUtc > capturedAtUtc && link.PersistedAtUtc <= capturedAtUtc
				&& (link.ReviewedAtUtc == null || link.ReviewedAtUtc <= capturedAtUtc)
				&& entity.ExpiresAtUtc > capturedAtUtc && entity.PersistedAtUtc <= capturedAtUtc
			orderby link.LabelValue, link.TargetId, link.Id
			select new { Link = link, Entity = entity })
			.Take(MaximumClassifications + 1).ToArrayAsync(cancellationToken);
		if (linkedClassifications.Length + classificationLabels.Length > MaximumClassifications)
		{
			throw new InvalidOperationException("analysis_classification_capacity_exceeded");
		}

		IQueryable<GameObservationRow> observations = db.GameObservations.IgnoreQueryFilters().AsNoTracking()
			.Where(row => row.ExpiresAtUtc > capturedAtUtc && row.PersistedAtUtc <= capturedAtUtc
				&& ids.Contains(row.UniverseId) && request.SourceIds.Contains(row.SourceId)
				&& row.ObservedAtUtc <= capturedAtUtc && row.WindowEndUtc <= capturedAtUtc && row.CollectedAtUtc <= capturedAtUtc
				&& (row.ObservedAtUtc >= startUtc && row.WindowStartUtc >= startUtc
					|| row.SourceId == "roblox" && row.MetricKey == "visits" && row.UnitScale == "count"
						&& row.ObservedAtUtc >= observationStartUtc && row.WindowStartUtc >= observationStartUtc));
		if (request.Regions.Length > 0)
		{
			observations = observations.Where(row => row.Region != null && request.Regions.Contains(row.Region));
		}
		if (request.Languages.Length > 0)
		{
			observations = observations.Where(row => row.Language != null && request.Languages.Contains(row.Language));
		}

		GameObservationRow[] observationRows = await observations.OrderBy(row => row.UniverseId).ThenBy(row => row.SourceId)
			.ThenBy(row => row.MetricKey).ThenBy(row => row.ObservedAtUtc).ThenBy(row => row.Id)
			.Take(MaximumObservations - manualPointCount + 1).ToArrayAsync(cancellationToken);
		if (observationRows.Length + manualPointCount > MaximumObservations)
		{
			throw new InvalidOperationException("analysis_observation_capacity_exceeded");
		}

		ExternalEntityRow[] contentRows = linkedClassifications.Select(row => row.Entity).DistinctBy(row => row.Id)
			.OrderBy(row => row.SourceId, StringComparer.Ordinal).ThenBy(row => row.ExternalEntityId, StringComparer.Ordinal)
			.ThenBy(row => row.Id).ToArray();
		string[] contentTargetIds = contentRows.Select(row => row.Id.ToString("D")).ToArray();
		ClassificationRow[] externalOrigins = await db.Classifications.IgnoreQueryFilters().AsNoTracking()
			.Where(row => row.TargetKind == "external_entity" && contentTargetIds.Contains(row.TargetId)
				&& row.LabelType == "origin_group" && row.Status == "accepted" && row.EvidenceCurrent
				&& row.PersistedAtUtc <= capturedAtUtc && row.ExpiresAtUtc > capturedAtUtc
				&& row.ReviewedAtUtc != null && row.ReviewedAtUtc <= capturedAtUtc)
			.OrderBy(row => row.TargetId).ThenBy(row => row.Id)
			.Take(MaximumClassifications - linkedClassifications.Length - classificationLabels.Length + 1)
			.ToArrayAsync(cancellationToken);
		if (externalOrigins.Length + linkedClassifications.Length + classificationLabels.Length > MaximumClassifications)
			throw new InvalidOperationException("analysis_classification_capacity_exceeded");
		ExternalObservationRow[] externalObservationRows = [];
		if (request.SourceIds.Contains("youtube") && request.Regions.Length == 0 && request.Languages.Length == 0)
		{
			Guid[] videoIds = contentRows.Where(row => row.SourceId == "youtube" && row.EntityKind == "video")
				.Select(row => row.Id).ToArray();
			DateTime externalStartUtc = capturedAtUtc - AnalysisTemporalPolicy.VisitsWindow - AnalysisTemporalPolicy.VisitsWindow
				- AnalysisTemporalPolicy.MaximumCurrentAge - AnalysisTemporalPolicy.BaselineTolerance;
			externalObservationRows = await (
				from observation in db.ExternalObservations.IgnoreQueryFilters().AsNoTracking()
				join entity in db.ExternalEntities.IgnoreQueryFilters().AsNoTracking() on observation.EntityId equals entity.Id
				where videoIds.Contains(observation.EntityId) && observation.SourceId == "youtube"
					&& observation.ExternalEntityId == entity.ExternalEntityId && observation.EntityKind == "video"
					&& observation.MetricKey == "views" && observation.UnitScale == "count" && observation.DataQuality == "observed"
					&& observation.Region == null && observation.Language == null
					&& observation.ExpiresAtUtc > capturedAtUtc && observation.PersistedAtUtc <= capturedAtUtc
					&& observation.CollectedAtUtc <= capturedAtUtc && observation.ObservedAtUtc <= capturedAtUtc
					&& observation.ObservedAtUtc >= externalStartUtc
					&& observation.WindowStartUtc == observation.ObservedAtUtc && observation.WindowEndUtc == observation.ObservedAtUtc
				orderby observation.ExternalEntityId, observation.ObservedAtUtc, observation.Id
				select observation)
				.Take(MaximumObservations - manualPointCount - observationRows.Length + 1).ToArrayAsync(cancellationToken);
			if (manualPointCount + observationRows.Length + externalObservationRows.Length > MaximumObservations)
			{
				throw new InvalidOperationException("analysis_observation_capacity_exceeded");
			}
		}

		var labelsByGame = selectedLabels.ToLookup(label => label.TargetId);
		GameListItemDto[] gameInputs = gameRows.Select(game =>
		{
			IEnumerable<ClassificationRow> gameLabels = labelsByGame[game.UniverseId.ToString(CultureInfo.InvariantCulture)];
			return new GameListItemDto(game.UniverseId, game.Name, game.DeveloperName,
				gameLabels.FirstOrDefault(label => label.LabelType == "mechanic")?.LabelValue,
				gameLabels.FirstOrDefault(label => label.LabelType == "theme")?.LabelValue,
				null, null, null, null, null, "insufficient_history", "low");
		}).ToArray();
		ObservationDto[] observationInputs = observationRows.Select(row => new ObservationDto(row.SourceId, row.ExternalEntityId,
			row.EntityKind, row.MetricKey, row.Value, row.UnitScale, row.WindowStartUtc, row.WindowEndUtc,
			row.ObservedAtUtc, row.CollectedAtUtc, row.Region, row.Language, row.DataQuality, row.Provenance, row.AdapterVersion)).ToArray();
		ObservationDto[] externalObservationInputs = externalObservationRows.Select(row => new ObservationDto(row.SourceId, row.ExternalEntityId,
			row.EntityKind, row.MetricKey, row.Value, row.UnitScale, row.WindowStartUtc, row.WindowEndUtc,
			row.ObservedAtUtc, row.CollectedAtUtc, row.Region, row.Language, row.DataQuality, row.Provenance, row.AdapterVersion)).ToArray();
		// Keep future metadata's corpus membership and timestamp, but never use its annotation as of an earlier capture.
		ExternalContentDto[] contentInputs = contentRows.Select(row => new ExternalContentDto(row.Id, row.SourceId, row.ExternalEntityId,
			row.EntityKind, row.Title, row.Url, row.PersistedAtUtc, row.ExpiresAtUtc,
			row.MetadataObservedAtUtc <= capturedAtUtc ? row.PublishedAtUtc : null,
			row.MetadataObservedAtUtc <= capturedAtUtc ? row.ChannelId : null, row.MetadataObservedAtUtc,
			row.MetadataObservedAtUtc <= capturedAtUtc ? row.MetadataProvenance : null,
			row.ContentMetadataObservedAtUtc <= capturedAtUtc ? row.Description : null,
			row.ContentMetadataObservedAtUtc <= capturedAtUtc ? row.Tags : null,
			row.ContentMetadataObservedAtUtc <= capturedAtUtc ? row.DurationSeconds : null,
			row.MetadataObservedAtUtc <= capturedAtUtc ? row.MetadataQuality : null,
			row.ContentMetadataObservedAtUtc,
			row.ContentMetadataObservedAtUtc <= capturedAtUtc ? row.ContentMetadataProvenance : null)).ToArray();
		DateTime earliestExpiry = gameRows.Select(row => row.ExpiresAtUtc).Concat(classificationLabels.Select(row => row.ExpiresAtUtc))
			.Concat(externalOrigins.Select(row => row.ExpiresAtUtc))
			.Concat(searchParents.Select(row => row.ExpiresAtUtc)).Append(searchImport?.ExpiresAtUtc ?? capturedAtUtc.AddDays(45))
			.Concat(linkedClassifications.Select(row => row.Link.ExpiresAtUtc))
			.Concat(contentRows.Select(row => row.ExpiresAtUtc))
			.Concat(externalObservationRows.Select(row => row.ExpiresAtUtc))
			.Concat(observationRows.Select(row => row.ExpiresAtUtc)).Append(capturedAtUtc.AddDays(45)).Min();
		ClassificationSuggestionDto[] classifications = classificationLabels.Concat(linkedClassifications.Select(row => row.Link)).Concat(externalOrigins)
			.OrderBy(row => row.TargetKind, StringComparer.Ordinal).ThenBy(row => row.TargetId, StringComparer.Ordinal)
			.ThenBy(row => row.LabelType, StringComparer.Ordinal).ThenBy(row => row.Id)
			.Select(row => new ClassificationSuggestionDto(row.Id, row.TargetKind, row.TargetId, row.LabelType, row.LabelValue,
				row.Confidence, row.Source, row.Status, row.EvidenceJson is null ? null
					: JsonSerializer.Deserialize<ClassificationEvidenceDto>(row.EvidenceJson, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
				row.ReviewedBy, row.ReviewedAtUtc, row.ReviewNote, row.PersistedAtUtc, row.ExpiresAtUtc)).ToArray();

		await transaction.CommitAsync(cancellationToken);
		return new AnalysisInput(request, capturedAtUtc, startUtc, capturedAtUtc, earliestExpiry, gameInputs, observationInputs,
			classifications, contentInputs, externalObservationInputs, searchImport,
			searchParents.Concat(gameRows).DistinctBy(row => row.UniverseId).ToDictionary(row => row.UniverseId, row => row.PersistedAtUtc),
			gameRows.Where(row => row.CreatedAtUtc.HasValue).ToDictionary(row => row.UniverseId, row => row.CreatedAtUtc!.Value));
	}

	private async Task<(GoogleTrendsImportDto Import, GameRow[] Parents, int PointCount)> ReadSearchImportAsync(
		Guid id, DateTime capturedAtUtc, CancellationToken cancellationToken)
	{
		// Project bounded JSON and an empty placeholder instead of ever transferring the original CSV.
		SearchImportRow? row = await db.SearchImports.FromSqlInterpolated($"""
			SELECT id, payload_hash, context_hash, raw_csv_sha256, ''::text AS raw_csv,
			    CASE WHEN octet_length(content_json::text) <= 1048576 THEN content_json ELSE 'null'::jsonb END AS content_json,
			    series_count, point_count, persisted_at_utc, expires_at_utc
			FROM search_imports WHERE id = {id}
			""").IgnoreQueryFilters().AsNoTracking()
			.SingleOrDefaultAsync(item => item.ExpiresAtUtc > capturedAtUtc && item.PersistedAtUtc <= capturedAtUtc, cancellationToken);
		if (row is null)
		{
			throw new JobExecutionException("analysis_search_import_missing_or_expired");
		}
		GoogleTrendsImportDto? content;
		try
		{
			content = JsonSerializer.Deserialize<GoogleTrendsImportDto>(row.ContentJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
		}
		catch (JsonException)
		{
			throw new JobExecutionException("analysis_search_import_invalid");
		}
		if (Encoding.UTF8.GetByteCount(row.ContentJson) > 1048576 || content is null || content.Id != id
			|| content.SourceId != "google_trends" || content.DataQuality != "manual_reported"
			|| content.MetricDefinition != "google_trends_web_relative_interest_v1"
			|| content.ContextHash != row.ContextHash || content.RawCsvSha256 != row.RawCsvSha256
			|| content.ExportedAtUtc.Kind != DateTimeKind.Utc || content.ExportedAtUtc > capturedAtUtc || content.Context is null
			|| content.Series is not { Count: >= 1 and <= 8 } || content.Series.Count != row.SeriesCount
			|| content.Series.Any(series => series is null || series.UniverseId <= 0 || series.Points is not { Count: >= 30 and <= 45 })
			|| content.Series.Select(series => series.UniverseId).Distinct().Count() != content.Series.Count)
		{
			throw new JobExecutionException("analysis_search_import_invalid");
		}
		int count = content.Series.Sum(series => series.Points.Count);
		if (count > 360 || count != row.PointCount)
		{
			throw new JobExecutionException("analysis_search_import_invalid");
		}
		long[] ids = content.Series.Select(series => series.UniverseId).ToArray();
		GameRow[] parents = await db.Games.IgnoreQueryFilters().AsNoTracking()
			.Where(game => ids.Contains(game.UniverseId) && game.PersistedAtUtc <= capturedAtUtc && game.ExpiresAtUtc > capturedAtUtc)
			.ToArrayAsync(cancellationToken);
		return (content with { PersistedAtUtc = row.PersistedAtUtc, ExpiresAtUtc = row.ExpiresAtUtc }, parents, count);
	}
}
