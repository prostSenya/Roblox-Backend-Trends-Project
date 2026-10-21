using System.Text.Json.Serialization;

namespace Roblox.Trends.Contracts;

public sealed record ClassificationEvidenceDto(
	string RuleId,
	string RuleVersion,
	string MatchedText,
	string TargetName,
	DateTime TargetPersistedAtUtc,
	string? RelatedGameName = null,
	DateTime? RelatedGamePersistedAtUtc = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EvidenceField = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EvidenceText = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? EvidenceObservedAtUtc = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? EvidenceWindowStartUtc = null);
