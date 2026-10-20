namespace Roblox.Trends.Contracts;

public sealed record ClassificationGenerateRequestDto(long[] UniverseIds, Guid[] ExternalEntityIds, ClassificationRuleDto[] LabelRules);
