namespace Roblox.Trends.Application.Jobs;

public sealed record ExternalCollectionJobPayload(string SourceId, string[] ExternalEntityIds, string? Query, int Limit = 50)
{
	public bool IsValid()
	{
		bool hasQuery = string.IsNullOrWhiteSpace(Query) == false;
		return SourceId == "youtube" && Limit is >= 1 and <= 100 && ExternalEntityIds is not null
			&& ExternalEntityIds.Length <= 100 && Query?.Length is not > 256 && Query?.Any(char.IsControl) != true
			&& (hasQuery && ExternalEntityIds.Length == 0
				|| hasQuery == false && ExternalEntityIds.Length > 0
					&& ExternalEntityIds.All(IsValidVideoId) && ExternalEntityIds.Distinct(StringComparer.Ordinal).Count() <= Limit);
	}

	private static bool IsValidVideoId(string? value) => value is { Length: 11 }
		&& value.All(character => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-');
}
