using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;
using Roblox.Trends.Domain.Analytics;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresTrendCatalog(TrendsDbContext db) : ITrendCatalog
{
	private const int DetailLimit = 100;

	public async Task<BackendResult<PagedResult<GameListItemDto>>> GetGamesAsync(GameQuery query, CancellationToken cancellationToken)
	{
		ValidatePage(query.Pagination);
		var games = db.Games.AsNoTracking();
		if (string.IsNullOrWhiteSpace(query.Search) == false)
		{
			games = games.Where(game => game.Name.Contains(query.Search));
		}
		if (string.IsNullOrWhiteSpace(query.Mechanic) == false)
		{
			games = games.Where(game => db.Classifications.Any(label => label.TargetKind == "game" && label.TargetId == game.UniverseId.ToString()
				&& label.Status == "accepted" && label.EvidenceCurrent && label.LabelType == "mechanic" && label.LabelValue == query.Mechanic));
		}
		if (string.IsNullOrWhiteSpace(query.Theme) == false)
		{
			games = games.Where(game => db.Classifications.Any(label => label.TargetKind == "game" && label.TargetId == game.UniverseId.ToString()
				&& label.Status == "accepted" && label.EvidenceCurrent && label.LabelType == "theme" && label.LabelValue == query.Theme));
		}
		var total = await games.LongCountAsync(cancellationToken);
		var items = await ProjectGames(games.OrderBy(game => game.Name).ThenBy(game => game.UniverseId)
			.Skip((query.Pagination.Page - 1) * query.Pagination.PageSize).Take(query.Pagination.PageSize)).ToListAsync(cancellationToken);
		return BackendResult<PagedResult<GameListItemDto>>.Success(new(items, query.Pagination.Page, query.Pagination.PageSize, total));
	}

	public async Task<BackendResult<GameDetailsDto>> GetGameAsync(UniverseId universeId, CancellationToken cancellationToken)
	{
		var game = await ProjectGames(db.Games.Where(row => row.UniverseId == universeId.Value)).SingleOrDefaultAsync(cancellationToken);
		if (game is null)
		{
			return BackendResult<GameDetailsDto>.NotFound();
		}
		var metadata = await db.Games.AsNoTracking().Where(row => row.UniverseId == universeId.Value)
			.Select(row => new { row.Description, row.DescriptionObservedAtUtc, row.DescriptionProvenance,
				Metadata = new GameMetadataDto(row.RootPlaceId,row.CreatedAtUtc,row.UpdatedAtUtc,row.GameUrl,row.CreatorId,row.CreatorType,
					row.MetadataObservedAtUtc,row.MetadataProvenance,row.MetadataQuality,row.IconUrl,row.IconObservedAtUtc,row.IconProvenance) })
			.SingleAsync(cancellationToken);
		var targetId = universeId.Value.ToString(CultureInfo.InvariantCulture);
		var labels = await db.Classifications.Where(row => row.Status == "accepted" && row.EvidenceCurrent && row.TargetKind == "game" && row.TargetId == targetId)
			.OrderBy(row => row.LabelType).ThenBy(row => row.Id).Take(DetailLimit)
			.Select(row => new ClassificationDto(row.LabelType, row.LabelValue, row.Confidence, row.Source)).ToArrayAsync(cancellationToken);
		var cutoff = db.RetentionNowUtc;
		var latest = db.GameObservations.FromSqlInterpolated($"""
			SELECT DISTINCT ON (metric_key, unit_scale) * FROM game_observations
			WHERE universe_id = {universeId.Value} AND expires_at_utc > {cutoff}
			ORDER BY metric_key, unit_scale, observed_at_utc DESC, id
			""");
		var summaries = await latest.OrderBy(row => row.MetricKey).ThenBy(row => row.UnitScale).Take(DetailLimit)
			.Select(row => new ObservationSummaryDto(row.MetricKey, row.UnitScale, row.Value, row.ObservedAtUtc, row.DataQuality))
			.ToArrayAsync(cancellationToken);
		var notes = await db.Notes.Where(row => row.TargetKind == "game" && row.TargetId == targetId)
			.OrderByDescending(row => row.CreatedAtUtc).ThenBy(row => row.Id).Take(DetailLimit)
			.Select(row => new NoteDto(row.Id, row.Author, row.Text, row.CreatedAtUtc)).ToArrayAsync(cancellationToken);
		var videoLinks = db.Classifications.AsNoTracking().Where(row => row.Status == "accepted" && row.EvidenceCurrent
			&& row.TargetKind == "external_entity" && row.LabelType == "game_link" && row.LabelValue == targetId);
		var relatedRows = await db.ExternalEntities.AsNoTracking().Where(entity => entity.EntityKind == "video"
			&& entity.Url != null && EF.Functions.ILike(entity.Url, "https://%")
			&& videoLinks.Any(link => link.TargetId == entity.Id.ToString()))
			.OrderBy(entity => entity.SourceId).ThenBy(entity => entity.ExternalEntityId).ThenBy(entity => entity.Id)
			.Take(DetailLimit)
			.Select(entity => new
			{
				Entity = entity,
				Link = videoLinks.Where(link => link.TargetId == entity.Id.ToString())
					.OrderByDescending(link => link.ReviewedAtUtc.HasValue).ThenByDescending(link => link.ReviewedAtUtc)
					.ThenBy(link => link.LabelValue).ThenBy(link => link.Id).First()
			}).ToArrayAsync(cancellationToken);
		var videos = relatedRows.Where(row => Uri.TryCreate(row.Entity.Url, UriKind.Absolute, out Uri? uri)
			&& uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrWhiteSpace(uri.Host) == false)
			.Select(row => new RelatedVideoDto(row.Entity.SourceId, row.Entity.ExternalEntityId, row.Entity.Title,
				row.Entity.Url!, row.Link.Confidence, row.Link.Id, ParseEvidence(row.Link.EvidenceJson))).ToArray();
		return BackendResult<GameDetailsDto>.Success(new(game, labels, summaries, videos, notes,
			metadata.Description, metadata.DescriptionObservedAtUtc, metadata.DescriptionProvenance, metadata.Metadata));
	}

	public async Task<BackendResult<PagedResult<MechanicRowDto>>> GetMechanicsAsync(PageQuery query, CancellationToken cancellationToken)
	{
		ValidatePage(query);
		var groups = RankLabels("mechanic");
		var total = await groups.LongCountAsync(cancellationToken);
		var items = await groups.OrderBy(row => row.Label).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
			.Select(row => new MechanicRowDto(row.Label, row.GameCount, null, null, "insufficient_history", "low")).ToListAsync(cancellationToken);
		return BackendResult<PagedResult<MechanicRowDto>>.Success(new(items, query.Page, query.PageSize, total));
	}

	public async Task<BackendResult<PagedResult<ThemeRowDto>>> GetThemesAsync(PageQuery query, CancellationToken cancellationToken)
	{
		ValidatePage(query);
		var groups = RankLabels("theme");
		var total = await groups.LongCountAsync(cancellationToken);
		var items = await groups.OrderBy(row => row.Label).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
			.Select(row => new ThemeRowDto(row.Label, row.GameCount, null, null, "insufficient_history", "low")).ToListAsync(cancellationToken);
		return BackendResult<PagedResult<ThemeRowDto>>.Success(new(items, query.Page, query.PageSize, total));
	}

	private static void ValidatePage(PageQuery query)
	{
		ArgumentNullException.ThrowIfNull(query);
		if (query.IsValid == false)
		{
			throw new ArgumentOutOfRangeException(nameof(query));
		}
	}

	private IQueryable<GameListItemDto> ProjectGames(IQueryable<GameRow> games)
	{
		IQueryable<GameObservationRow> currentCcu = GetCurrentCcuObservations();
		return games.Select(game => new GameListItemDto(
			game.UniverseId, game.Name, game.DeveloperName,
			db.Classifications.Where(label => label.Status == "accepted" && label.EvidenceCurrent && label.TargetKind == "game" && label.TargetId == game.UniverseId.ToString() && label.LabelType == "mechanic")
				.OrderByDescending(label => label.ReviewedAtUtc.HasValue).ThenByDescending(label => label.ReviewedAtUtc)
				.ThenBy(label => label.LabelValue).ThenBy(label => label.Id).Select(label => label.LabelValue).FirstOrDefault(),
			db.Classifications.Where(label => label.Status == "accepted" && label.EvidenceCurrent && label.TargetKind == "game" && label.TargetId == game.UniverseId.ToString() && label.LabelType == "theme")
				.OrderByDescending(label => label.ReviewedAtUtc.HasValue).ThenByDescending(label => label.ReviewedAtUtc)
				.ThenBy(label => label.LabelValue).ThenBy(label => label.Id).Select(label => label.LabelValue).FirstOrDefault(),
			null,
			currentCcu.Where(row => row.UniverseId == game.UniverseId)
				.GroupBy(row => row.ObservedAtUtc).OrderByDescending(group => group.Key)
				.Select(group => group.Min(row => row.Value) == group.Max(row => row.Value) ? (int?)group.Min(row => row.Value) : null)
				.FirstOrDefault(),
			null, null, null, "insufficient_history", "low"));
	}

	private IQueryable<GameObservationRow> GetCurrentCcuObservations()
	{
		DateTime nowUtc = db.RetentionNowUtc;
		DateTime earliestCurrentUtc = nowUtc - AnalysisTemporalPolicy.MaximumCurrentAge;
		return db.GameObservations.Where(row => row.SourceId == "roblox" && row.EntityKind == "game"
			&& row.ExternalEntityId == row.UniverseId.ToString() && row.DataQuality == "observed"
			&& row.MetricKey == "ccu" && row.UnitScale == "concurrent_players" && row.Region == null && row.Language == null
			&& row.ObservedAtUtc >= earliestCurrentUtc && row.ObservedAtUtc <= nowUtc && row.PersistedAtUtc <= nowUtc
			&& row.CollectedAtUtc >= row.ObservedAtUtc && row.CollectedAtUtc <= nowUtc
			&& row.WindowStartUtc == row.ObservedAtUtc && row.WindowEndUtc == row.ObservedAtUtc
			&& row.Value >= 0m && row.Value <= int.MaxValue && row.Value == decimal.Truncate(row.Value));
	}

	private IQueryable<LabelCount> RankLabels(string labelType) => db.Classifications
		.Where(label => label.Status == "accepted" && label.EvidenceCurrent && label.TargetKind == "game" && label.LabelType == labelType
			&& db.Games.Any(game => game.UniverseId.ToString() == label.TargetId))
		.GroupBy(label => label.LabelValue).Select(group => new LabelCount { Label = group.Key, GameCount = group.Select(label => label.TargetId).Distinct().Count() });

	private static ClassificationEvidenceDto? ParseEvidence(string? json) => json is null ? null
		: JsonSerializer.Deserialize<ClassificationEvidenceDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));

	private sealed class LabelCount
	{
		public string Label { get; init; } = string.Empty;
		public int GameCount { get; init; }
	}
}
