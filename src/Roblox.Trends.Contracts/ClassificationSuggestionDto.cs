namespace Roblox.Trends.Contracts;

public sealed record ClassificationSuggestionDto(
	Guid Id,
	string TargetKind,
	string TargetId,
	string LabelType,
	string LabelValue,
	string Confidence,
	string Source,
	string Status,
	ClassificationEvidenceDto? Evidence,
	string? ReviewedBy,
	DateTime? ReviewedAtUtc,
	string? ReviewNote,
	DateTime PersistedAtUtc,
	DateTime ExpiresAtUtc,
	bool EvidenceCurrent = true);
