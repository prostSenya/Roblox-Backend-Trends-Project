namespace Roblox.Trends.Contracts;

public sealed record ClassificationDto(
	string LabelType,
	string LabelValue,
	string Confidence,
	string Source);
