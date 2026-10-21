using System.Text.Json.Serialization;

namespace Roblox.Trends.Contracts;

public sealed record ClassificationProposalRequestDto(string TargetKind, string TargetId, string LabelType, string LabelValue, string Reason,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EvidenceField = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? EvidenceObservedAtUtc = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? EvidenceWindowStartUtc = null);
