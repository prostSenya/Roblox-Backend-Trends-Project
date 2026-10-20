namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendFeedTransition(
	DateTime FromDayUtc, DateTime ToDayUtc, string FromStage, string ToStage);
