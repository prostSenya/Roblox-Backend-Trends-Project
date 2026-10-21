namespace Roblox.Trends.Contracts;

public sealed record GameProductEvidenceDto(DateTime? OfficialCreatedAtUtc, decimal? AgeDays,
	int? PeerGames, int? PeerOwnerGroups, string? OwnerGroup, IReadOnlyList<Guid> ClassificationIds,
	IReadOnlyList<string> OriginGroups, decimal ComponentsCoverage, decimal HistoryCoverage,
	decimal IndependenceCoverage, decimal QualityCoverage, decimal? ConfidenceScore,
	decimal? RelativeVelocityChange, decimal? PreviousYouTubeActivityViewsPerDay,
	bool IndependentExternalConfirmation, bool AnomalyConfirmed, IReadOnlyList<string> Reasons);
