namespace Roblox.Trends.Contracts;

public sealed record GoogleTrendsSearchPolicyDto(
	int WindowDays,
	int MaximumAgeSeconds,
	string AnchorSelection,
	string InterestFormula,
	string DeltaFormula,
	string MissingDataPolicy,
	string SelectionPolicy);
