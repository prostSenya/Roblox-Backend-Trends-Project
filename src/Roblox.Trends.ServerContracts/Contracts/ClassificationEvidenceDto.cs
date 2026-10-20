namespace Roblox.Trends.Contracts;

public sealed record ClassificationEvidenceDto(
	string RuleId,
	string RuleVersion,
	string MatchedText,
	string TargetName,
	DateTime TargetPersistedAtUtc,
	string? RelatedGameName = null,
	DateTime? RelatedGamePersistedAtUtc = null);
