namespace Roblox.Trends.Domain.Classification;

public sealed record TitleLabelMatch(string LabelType, string LabelValue, string MatchedText, string Confidence, string RuleId);
