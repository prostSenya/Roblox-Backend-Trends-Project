using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Classification;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresContentClassification(TrendsDbContext db) : IContentClassification
{
	private const string ManualVersion = "manual-v1";

	public async Task<BackendResult<ClassificationBatchDto>> GenerateAsync(ClassificationGenerateRequestDto request, CancellationToken cancellationToken)
	{
		if (ClassificationRequestValidator.IsValid(request) == false)
		{
			return BackendResult<ClassificationBatchDto>.Invalid("invalid_classification_request");
		}
		try
		{
			foreach (ClassificationRuleDto rule in request.LabelRules)
			{
				ContentTitleMatcher.MatchLabels("validation", rule.LabelType, rule.LabelValue, rule.Phrases);
			}
		}
		catch (ArgumentException)
		{
			return BackendResult<ClassificationBatchDto>.Invalid("invalid_classification_rule");
		}
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		long[] gameIds = request.UniverseIds.Distinct().Order().ToArray();
		Guid[] externalIds = request.ExternalEntityIds.Distinct().Order().ToArray();
		await LockParentsAsync(gameIds, externalIds, cancellationToken);
		DateTime now = await ReadNowAsync(cancellationToken);
		GameRow[] games = await db.Games.IgnoreQueryFilters().AsNoTracking()
			.Where(row => gameIds.Contains(row.UniverseId) && row.ExpiresAtUtc > now).OrderBy(row => row.UniverseId).ToArrayAsync(cancellationToken);
		ExternalEntityRow[] entities = await db.ExternalEntities.IgnoreQueryFilters().AsNoTracking()
			.Where(row => externalIds.Contains(row.Id) && row.ExpiresAtUtc > now).OrderBy(row => row.Id).ToArrayAsync(cancellationToken);
		if (games.Length != gameIds.Length || entities.Length != externalIds.Length)
		{
			return BackendResult<ClassificationBatchDto>.NotFound();
		}

		var suggestions = new Dictionary<Guid, ClassificationRow>();
		var diagnostics = new List<string>();
		GameTitle[] titles = games.Where(game => IsUsableTitle(game.Name)).Select(game => new GameTitle(game.UniverseId, game.Name)).ToArray();
		foreach (GameRow game in games)
		{
			if (IsUsableTitle(game.Name) == false)
			{
				diagnostics.Add($"metadata_title_unavailable:game:{GameId(game.UniverseId)}");
				continue;
			}
			AddLabels("game", GameId(game.UniverseId), game.Name, game.PersistedAtUtc, game.ExpiresAtUtc);
			if (game.Description is { Length: > 0 and <= 4096 } description && !string.IsNullOrWhiteSpace(description)
				&& game.DescriptionObservedAtUtc is DateTime observedAtUtc)
			{
				foreach (ClassificationRuleDto rule in request.LabelRules)
				{
					foreach (TitleLabelMatch match in ContentTitleMatcher.MatchDescriptionLabels(description,
						rule.LabelType, rule.LabelValue, rule.Phrases))
					{
						var evidence = new ClassificationEvidenceDto(match.RuleId, ContentTitleMatcher.DescriptionRuleVersion,
							match.MatchedText, game.Name, game.PersistedAtUtc, EvidenceField: "description",
							EvidenceText: description, EvidenceObservedAtUtc: observedAtUtc);
						Add(NewRow("game", GameId(game.UniverseId), rule.LabelType, rule.LabelValue.Trim(),
							ContentTitleMatcher.DescriptionRuleVersion, evidence, now, game.ExpiresAtUtc));
					}
				}
			}
		}
		foreach (ExternalEntityRow entity in entities)
		{
			if (IsUsableTitle(entity.Title) == false)
			{
				diagnostics.Add($"metadata_title_unavailable:external_entity:{entity.Id:D}");
				continue;
			}
			AddLabels("external_entity", entity.Id.ToString("D"), entity.Title, entity.PersistedAtUtc, entity.ExpiresAtUtc);
			if (entity.EntityKind == "video" && ClassificationRequestValidator.IsSource(entity.SourceId))
			{
				foreach (TitleGameMatch match in ContentTitleMatcher.MatchGames(entity.Title, titles))
				{
					GameRow game = games.Single(row => row.UniverseId == match.UniverseId);
					var evidence = new ClassificationEvidenceDto(match.RuleId, ContentTitleMatcher.RuleVersion,
						match.MatchedText, entity.Title, entity.PersistedAtUtc, game.Name, game.PersistedAtUtc);
					Add(NewRow("external_entity", entity.Id.ToString("D"), "game_link", GameId(game.UniverseId),
						ContentTitleMatcher.RuleVersion, evidence, now, Min(entity.ExpiresAtUtc, game.ExpiresAtUtc), match.Confidence));
				}
			}
		}
		if (suggestions.Count > ClassificationRequestValidator.MaximumSuggestions)
		{
			return BackendResult<ClassificationBatchDto>.Invalid("classification_suggestion_capacity_exceeded");
		}
		ClassificationRow[] saved = await SaveSuggestionsAsync(suggestions.Values, now, cancellationToken);
		DateTime finishedAtUtc = await ReadNowAsync(cancellationToken);
		if (games.Any(row => row.ExpiresAtUtc <= finishedAtUtc) || entities.Any(row => row.ExpiresAtUtc <= finishedAtUtc))
		{
			return BackendResult<ClassificationBatchDto>.NotFound();
		}
		await transaction.CommitAsync(cancellationToken);
		if (saved.Length == 0)
		{
			diagnostics.Add("no_matching_title_or_description_phrases");
		}
		return BackendResult<ClassificationBatchDto>.Success(new(saved.Select(ToDto).ToArray(), diagnostics));

		void AddLabels(string targetKind, string targetId, string title, DateTime persisted, DateTime expiry)
		{
			foreach (ClassificationRuleDto rule in request.LabelRules)
			{
				foreach (TitleLabelMatch match in ContentTitleMatcher.MatchLabels(title, rule.LabelType, rule.LabelValue, rule.Phrases))
				{
					var evidence = new ClassificationEvidenceDto(match.RuleId, ContentTitleMatcher.RuleVersion, match.MatchedText, title, persisted);
					Add(NewRow(targetKind, targetId, rule.LabelType, rule.LabelValue.Trim(), ContentTitleMatcher.RuleVersion, evidence, now, expiry));
				}
			}
		}
		void Add(ClassificationRow row)
		{
			// A bounded request may match several phrases; retain at most one extra entry to detect overflow before any write.
			if (suggestions.Count <= ClassificationRequestValidator.MaximumSuggestions)
			{
				suggestions.TryAdd(row.Id, row);
			}
		}
	}

	public async Task<BackendResult<ClassificationSuggestionDto>> ProposeAsync(ClassificationProposalRequestDto request, CancellationToken cancellationToken)
	{
		if (ClassificationRequestValidator.IsValid(request) == false)
		{
			return BackendResult<ClassificationSuggestionDto>.Invalid("invalid_classification_request");
		}
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		(long[] gameIds, Guid[] externalIds) = ParentIds(request.TargetKind, request.TargetId, request.LabelType, request.LabelValue);
		await LockParentsAsync(gameIds, externalIds, cancellationToken);
		DateTime now = await ReadNowAsync(cancellationToken);
		ParentEvidence? parents = await LoadParentsAsync(request.TargetKind, request.TargetId, request.LabelType, request.LabelValue, now, cancellationToken);
		if (parents is null)
		{
			return BackendResult<ClassificationSuggestionDto>.NotFound();
		}
		if (request.LabelType == "anomaly_review" && await MatchesAnomalySampleAsync(request.TargetId,
			request.EvidenceWindowStartUtc, request.EvidenceObservedAtUtc, now, cancellationToken) == false)
		{
			return BackendResult<ClassificationSuggestionDto>.Invalid("anomaly_evidence_sample_mismatch");
		}
		bool metadataContext = request.LabelType is "owner_group" or "origin_group" or "social_format";
		var evidence = new ClassificationEvidenceDto("manual_proposal", ManualVersion, request.Reason.Trim(),
			parents.TargetName, parents.TargetPersistedAtUtc, parents.RelatedGameName, parents.RelatedGamePersistedAtUtc,
			EvidenceField: metadataContext ? "metadata_context" : request.EvidenceField,
			EvidenceText: metadataContext ? parents.MetadataFingerprint : null,
			EvidenceObservedAtUtc: request.EvidenceObservedAtUtc, EvidenceWindowStartUtc: request.EvidenceWindowStartUtc);
		ClassificationRow row = NewRow(request.TargetKind, request.TargetId, request.LabelType, request.LabelValue.Trim(), ManualVersion,
			evidence, now, parents.ExpiresAtUtc);
		ClassificationRow saved = (await SaveSuggestionsAsync([row], now, cancellationToken)).Single();
		if (parents.ExpiresAtUtc <= await ReadNowAsync(cancellationToken))
		{
			return BackendResult<ClassificationSuggestionDto>.NotFound();
		}
		await transaction.CommitAsync(cancellationToken);
		return BackendResult<ClassificationSuggestionDto>.Success(ToDto(saved));
	}

	public async Task<BackendResult<ClassificationSuggestionDto>> ReviewAsync(Guid id, ClassificationReviewRequestDto request, CancellationToken cancellationToken)
	{
		if (id == Guid.Empty || ClassificationRequestValidator.IsValid(request) == false)
		{
			return BackendResult<ClassificationSuggestionDto>.Invalid("invalid_classification_review");
		}
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		ClassificationRow? initial = await db.Classifications.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
		if (initial is null)
		{
			return BackendResult<ClassificationSuggestionDto>.NotFound();
		}
		(long[] gameIds, Guid[] externalIds) = ParentIds(initial.TargetKind, initial.TargetId, initial.LabelType, initial.LabelValue);
		await LockParentsAsync(gameIds, externalIds, cancellationToken);
		await using (var rowLock = await PostgresCommands.CreateAsync(db, "SELECT id FROM classifications WHERE id = @id FOR UPDATE", cancellationToken, ("id", id)))
		{
			await rowLock.ExecuteScalarAsync(cancellationToken);
		}
		DateTime now = await ReadNowAsync(cancellationToken);
		ClassificationRow? row = await db.Classifications.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
		if (row is null || row.ExpiresAtUtc <= now)
		{
			return BackendResult<ClassificationSuggestionDto>.NotFound();
		}
		ParentEvidence? parents = await LoadParentsAsync(row.TargetKind, row.TargetId, row.LabelType, row.LabelValue, now, cancellationToken);
		if (parents is null)
		{
			return BackendResult<ClassificationSuggestionDto>.NotFound();
		}
		ClassificationEvidenceDto? evidence = ReadEvidence(row.EvidenceJson);
		if (request.Decision == "accept" && row.LabelType == "anomaly_review" && (evidence is null
			|| await MatchesAnomalySampleAsync(row.TargetId, evidence.EvidenceWindowStartUtc, evidence.EvidenceObservedAtUtc, now, cancellationToken) == false))
		{
			return BackendResult<ClassificationSuggestionDto>.Conflict("anomaly_evidence_sample_changed");
		}
		if (request.Decision == "accept" && (row.EvidenceCurrent == false || row.EvidenceJson is not null && (evidence is null || evidence.TargetName != parents.TargetName
			|| evidence.TargetPersistedAtUtc != parents.TargetPersistedAtUtc || evidence.RelatedGameName != parents.RelatedGameName
			|| evidence.RelatedGamePersistedAtUtc != parents.RelatedGamePersistedAtUtc
			|| evidence.EvidenceField == "description" && (evidence.EvidenceText != parents.Description
				|| evidence.EvidenceObservedAtUtc != parents.DescriptionObservedAtUtc)
			|| evidence.EvidenceField == "metadata_context" && evidence.EvidenceText != parents.MetadataFingerprint)))
		{
			return BackendResult<ClassificationSuggestionDto>.Conflict("classification_evidence_changed");
		}
		string status = request.Decision == "accept" ? "accepted" : "rejected";
		if (row.Status != status)
		{
			if (row.Status != request.ExpectedStatus)
			{
				return BackendResult<ClassificationSuggestionDto>.Conflict("classification_review_conflict");
			}
			await using var update = await PostgresCommands.CreateAsync(db, """
				UPDATE classifications SET status = @status, confidence = @confidence, reviewed_by = @reviewer,
				    reviewed_at_utc = @now, review_note = @note WHERE id = @id
				    AND (@status <> 'accepted' OR evidence_current = TRUE) AND expires_at_utc > clock_timestamp() AND @parentExpiry > clock_timestamp()
				""", cancellationToken, ("status", status), ("confidence", status == "accepted" ? "manual" : "low"),
				("reviewer", request.Reviewer.Trim()), ("now", now), ("note", request.Note?.Trim()), ("id", id), ("parentExpiry", parents.ExpiresAtUtc));
			if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
			{
				return BackendResult<ClassificationSuggestionDto>.NotFound();
			}
			row.Status = status;
			row.Confidence = status == "accepted" ? "manual" : "low";
			row.ReviewedBy = request.Reviewer.Trim();
			row.ReviewedAtUtc = now;
			row.ReviewNote = request.Note?.Trim();
		}
		DateTime finishedAtUtc = await ReadNowAsync(cancellationToken);
		if (row.ExpiresAtUtc <= finishedAtUtc || parents.ExpiresAtUtc <= finishedAtUtc)
		{
			return BackendResult<ClassificationSuggestionDto>.NotFound();
		}
		await transaction.CommitAsync(cancellationToken);
		return BackendResult<ClassificationSuggestionDto>.Success(ToDto(row));
	}

	public async Task<BackendResult<PagedResult<ClassificationSuggestionDto>>> ListAsync(ClassificationSuggestionQuery query, CancellationToken cancellationToken)
	{
		if (ClassificationRequestValidator.IsValid(query) == false)
		{
			return BackendResult<PagedResult<ClassificationSuggestionDto>>.Invalid("invalid_classification_query");
		}
		IQueryable<ClassificationRow> rows = db.Classifications.AsNoTracking().Where(row =>
			(row.TargetKind == "game" && db.Games.Any(game => game.UniverseId.ToString() == row.TargetId)
				|| row.TargetKind == "external_entity" && db.ExternalEntities.Any(entity => entity.Id.ToString() == row.TargetId))
			&& (row.LabelType != "game_link" || db.Games.Any(game => game.UniverseId.ToString() == row.LabelValue)));
		if (query.Status is not null)
		{
			rows = rows.Where(row => row.Status == query.Status);
		}
		if (query.TargetKind is not null)
		{
			rows = rows.Where(row => row.TargetKind == query.TargetKind);
		}
		if (query.TargetId is not null)
		{
			rows = rows.Where(row => row.TargetId == query.TargetId);
		}
		long count = await rows.LongCountAsync(cancellationToken);
		ClassificationRow[] items = await rows.OrderBy(row => row.PersistedAtUtc).ThenBy(row => row.Id)
			.Skip((query.Pagination.Page - 1) * query.Pagination.PageSize).Take(query.Pagination.PageSize).ToArrayAsync(cancellationToken);
		return BackendResult<PagedResult<ClassificationSuggestionDto>>.Success(new(items.Select(ToDto).ToArray(), query.Pagination.Page, query.Pagination.PageSize, count));
	}

	public async Task<BackendResult<PagedResult<ExternalContentDto>>> ReadContentAsync(PageQuery pagination, string? sourceId, CancellationToken cancellationToken)
	{
		if (pagination is null || pagination.IsValid == false || ClassificationRequestValidator.IsSource(sourceId) == false)
		{
			return BackendResult<PagedResult<ExternalContentDto>>.Invalid("invalid_content_query");
		}
		IQueryable<ExternalEntityRow> rows = db.ExternalEntities.AsNoTracking();
		if (sourceId is not null)
		{
			rows = rows.Where(row => row.SourceId == sourceId);
		}
		long count = await rows.LongCountAsync(cancellationToken);
		ExternalContentDto[] items = await rows.OrderBy(row => row.SourceId).ThenBy(row => row.ExternalEntityId).ThenBy(row => row.Id)
			.Skip((pagination.Page - 1) * pagination.PageSize).Take(pagination.PageSize)
			.Select(row => new ExternalContentDto(row.Id, row.SourceId, row.ExternalEntityId, row.EntityKind, row.Title, row.Url, row.PersistedAtUtc, row.ExpiresAtUtc,
				row.PublishedAtUtc, row.ChannelId, row.MetadataObservedAtUtc, row.MetadataProvenance,
				row.Description,row.Tags,row.DurationSeconds,row.MetadataQuality,row.ContentMetadataObservedAtUtc,row.ContentMetadataProvenance))
			.ToArrayAsync(cancellationToken);
		return BackendResult<PagedResult<ExternalContentDto>>.Success(new(items, pagination.Page, pagination.PageSize, count));
	}

	private static ClassificationRow NewRow(string kind, string id, string type, string value, string source,
		ClassificationEvidenceDto evidence, DateTime now, DateTime parentExpiry, string confidence = "low")
	{
		string evidenceJson = JsonSerializer.Serialize(evidence);
		Guid key = new(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { kind, id, type, value, source, evidenceJson })))[..16]);
		return new ClassificationRow
		{
			Id = key, TargetKind = kind, TargetId = id, LabelType = type, LabelValue = value, Confidence = confidence, Source = source,
			Status = "suggested", EvidenceJson = evidenceJson, PersistedAtUtc = now, ExpiresAtUtc = Min(now.AddDays(45), parentExpiry)
		};
	}

	private async Task<ClassificationRow[]> SaveSuggestionsAsync(IEnumerable<ClassificationRow> suggestions, DateTime now, CancellationToken cancellationToken)
	{
		ClassificationRow[] values = suggestions.OrderBy(row => row.Id).ToArray();
		foreach (ClassificationRow row in values)
		{
			await using var command = await PostgresCommands.CreateAsync(db, """
				INSERT INTO classifications (id, target_kind, target_id, label_type, label_value, confidence, source, status,
				    evidence_json, persisted_at_utc, expires_at_utc)
				VALUES (@id, @kind, @target, @type, @value, @confidence, @source, 'suggested', CAST(@evidence AS jsonb), @now, @expiry)
				ON CONFLICT (id) DO NOTHING
				""", cancellationToken, ("id", row.Id), ("kind", row.TargetKind), ("target", row.TargetId), ("type", row.LabelType),
				("value", row.LabelValue), ("source", row.Source), ("confidence", row.Confidence), ("evidence", row.EvidenceJson),
				("now", row.PersistedAtUtc), ("expiry", row.ExpiresAtUtc));
			await command.ExecuteNonQueryAsync(cancellationToken);
		}
		Guid[] ids = values.Select(row => row.Id).ToArray();
		return await db.Classifications.IgnoreQueryFilters().AsNoTracking().Where(row => ids.Contains(row.Id) && row.ExpiresAtUtc > now)
			.OrderBy(row => row.Id).ToArrayAsync(cancellationToken);
	}

	private async Task LockParentsAsync(long[] gameIds, Guid[] externalIds, CancellationToken cancellationToken)
	{
		await using (var games = await PostgresCommands.CreateAsync(db,
			"SELECT universe_id FROM games WHERE universe_id = ANY(@ids) ORDER BY universe_id FOR UPDATE", cancellationToken, ("ids", gameIds)))
		{
			await using var reader = await games.ExecuteReaderAsync(cancellationToken);
			while (await reader.ReadAsync(cancellationToken)) { }
		}
		await using var entities = await PostgresCommands.CreateAsync(db,
			"SELECT id FROM external_entities WHERE id = ANY(@ids) ORDER BY id FOR UPDATE", cancellationToken, ("ids", externalIds));
		await using var entityReader = await entities.ExecuteReaderAsync(cancellationToken);
		while (await entityReader.ReadAsync(cancellationToken)) { }
	}

	private async Task<DateTime> ReadNowAsync(CancellationToken cancellationToken)
	{
		await using var command = await PostgresCommands.CreateAsync(db, "SELECT clock_timestamp()", cancellationToken);
		return (DateTime)(await command.ExecuteScalarAsync(cancellationToken))!;
	}

	private async Task<ParentEvidence?> LoadParentsAsync(string targetKind, string targetId, string labelType, string labelValue, DateTime now, CancellationToken cancellationToken)
	{
		string name;
		string? description = null;
		DateTime? descriptionObservedAtUtc = null;
		DateTime persisted;
		DateTime expiry;
		string metadataFingerprint;
		if (targetKind == "game" && long.TryParse(targetId, NumberStyles.None, CultureInfo.InvariantCulture, out long gameId))
		{
			GameRow? game = await db.Games.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(row => row.UniverseId == gameId && row.ExpiresAtUtc > now, cancellationToken);
			if (game is null) { return null; }
			name = game.Name; persisted = game.PersistedAtUtc; expiry = game.ExpiresAtUtc;
			description = game.Description; descriptionObservedAtUtc = game.DescriptionObservedAtUtc;
			metadataFingerprint = Fingerprint(new { game.Name, game.Description, game.UpdatedAtUtc, game.CreatorId, game.CreatorType });
		}
		else if (targetKind == "external_entity" && Guid.TryParse(targetId, out Guid externalId))
		{
			ExternalEntityRow? entity = await db.ExternalEntities.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(row => row.Id == externalId && row.ExpiresAtUtc > now, cancellationToken);
			if (entity is null || labelType == "game_link" && (entity.EntityKind != "video"
				|| ClassificationRequestValidator.IsSource(entity.SourceId) == false)) { return null; }
			name = entity.Title; persisted = entity.PersistedAtUtc; expiry = entity.ExpiresAtUtc;
			metadataFingerprint = Fingerprint(new { entity.Title, entity.Url, entity.ChannelId, entity.PublishedAtUtc,
				entity.Description, entity.Tags, entity.DurationSeconds });
		}
		else { return null; }
		GameRow? related = null;
		if (labelType == "game_link")
		{
			if (long.TryParse(labelValue, NumberStyles.None, CultureInfo.InvariantCulture, out long linkedId) == false) { return null; }
			related = await db.Games.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(row => row.UniverseId == linkedId && row.ExpiresAtUtc > now, cancellationToken);
			if (related is null) { return null; }
			expiry = Min(expiry, related.ExpiresAtUtc);
		}
		return new(name, persisted, related?.Name, related?.PersistedAtUtc, expiry, description, descriptionObservedAtUtc, metadataFingerprint);
	}

	private async Task<bool> MatchesAnomalySampleAsync(string targetId, DateTime? start, DateTime? end, DateTime now,
		CancellationToken cancellationToken)
	{
		if (start is null || end is null || start >= end || end > now || long.TryParse(targetId, out long id) == false)
		{
			return false;
		}
		var rows = db.GameObservations.IgnoreQueryFilters().AsNoTracking().Where(row => row.UniverseId == id && row.SourceId == "roblox"
			&& row.ExpiresAtUtc > now && row.MetricKey == "visits" && row.UnitScale == "count"
			&& row.Region == null && row.Language == null && row.DataQuality == "observed"
			&& row.ObservedAtUtc <= now && row.WindowStartUtc == row.ObservedAtUtc && row.WindowEndUtc == row.ObservedAtUtc
			&& row.Value >= 0 && row.Value == decimal.Truncate(row.Value));
		DateTime? latest = await rows.Select(row => (DateTime?)row.ObservedAtUtc).MaxAsync(cancellationToken);
		return latest == end && await rows.AnyAsync(row => row.ObservedAtUtc == start, cancellationToken);
	}

	private static string Fingerprint<T>(T metadata) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(metadata)));

	private static (long[] GameIds, Guid[] ExternalIds) ParentIds(string kind, string id, string labelType, string labelValue)
	{
		long[] gameIds = kind == "game" && long.TryParse(id, out long gameId) ? [gameId]
			: labelType == "game_link" && long.TryParse(labelValue, out long linkedId) ? [linkedId] : [];
		Guid[] externalIds = kind == "external_entity" && Guid.TryParse(id, out Guid externalId) ? [externalId] : [];
		return (gameIds, externalIds);
	}

	private static ClassificationEvidenceDto? ReadEvidence(string? json)
	{
		if (json is null || json.Length > 16384) { return null; }
		try { return JsonSerializer.Deserialize<ClassificationEvidenceDto>(json); }
		catch (JsonException) { return null; }
	}

	private static ClassificationSuggestionDto ToDto(ClassificationRow row) => new(row.Id, row.TargetKind, row.TargetId,
		row.LabelType, row.LabelValue, row.Confidence, row.Source,
		row.Status, ReadEvidence(row.EvidenceJson), row.ReviewedBy,
		row.ReviewedAtUtc, row.ReviewNote, row.PersistedAtUtc, row.ExpiresAtUtc, row.EvidenceCurrent);
	private static string GameId(long value) => value.ToString(CultureInfo.InvariantCulture);
	private static bool IsUsableTitle(string value) => string.IsNullOrWhiteSpace(value) == false && value.Length <= 512;
	private static DateTime Min(DateTime first, DateTime second) => first < second ? first : second;
	private sealed record ParentEvidence(string TargetName, DateTime TargetPersistedAtUtc, string? RelatedGameName,
		DateTime? RelatedGamePersistedAtUtc, DateTime ExpiresAtUtc, string? Description, DateTime? DescriptionObservedAtUtc,
		string MetadataFingerprint);
}
