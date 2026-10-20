namespace Roblox.Trends.Contracts;

public sealed record ClassificationProposalRequestDto(string TargetKind, string TargetId, string LabelType, string LabelValue, string Reason);
