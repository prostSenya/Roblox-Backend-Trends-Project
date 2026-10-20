using System.Text.Json;

namespace Roblox.Trends.Application.Discovery;

/// <summary>Immutable job plan. Old persisted three-field payloads continue to run the old two-chart path.</summary>
public sealed record RobloxDiscoveryPlan(int Version, string CatalogVersion, IReadOnlyList<string> SortIds)
{
	public static RobloxDiscoveryPlan Legacy { get; } = new(1, "legacy-two-charts", Array.AsReadOnly(new[] { "top-trending", "up-and-coming" }));
	public static RobloxDiscoveryPlan Genre { get; } = new(2, RobloxGenreCatalog.Version,
		Array.AsReadOnly(RobloxGenreCatalog.Sorts.Select(sort => sort.SortId).ToArray()));

	public static bool TryParse(string payload, out RobloxDiscoveryPlan plan)
	{
		plan = Legacy;
		if (string.IsNullOrWhiteSpace(payload) || payload.Length > 2048) return false;
		try
		{
			using JsonDocument document = JsonDocument.Parse(payload);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object ||
				!root.TryGetProperty("country", out var country) || country.GetString() != "all" ||
				!root.TryGetProperty("device", out var device) || device.GetString() != "all" ||
				!root.TryGetProperty("sortIds", out var sorts) || sorts.ValueKind != JsonValueKind.Array ||
				sorts.GetArrayLength() is < 2 or > RobloxGenreCatalog.MaximumSorts ||
				sorts.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.String)) return false;
			string[] ids = sorts.EnumerateArray().Select(value => value.GetString()!).ToArray();
			if (!root.TryGetProperty("version", out var version))
			{
				if (root.EnumerateObject().Count() != 3 || !ids.SequenceEqual(Legacy.SortIds)) return false;
				plan = Legacy;
				return true;
			}
			if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int versionNumber) || versionNumber != 2 ||
				root.EnumerateObject().Count() != 5 ||
				!root.TryGetProperty("catalogVersion", out var catalog) || catalog.ValueKind != JsonValueKind.String ||
				catalog.GetString() != RobloxGenreCatalog.Version) return false;
			RobloxGenreCatalog.ValidatePlan(ids);
			plan = Genre;
			return true;
		}
		catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException) { return false; }
	}
}
