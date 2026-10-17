using System.Text.Json;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ContractSerializationTests
{
	private static readonly JsonSerializerOptions s_options = new(JsonSerializerDefaults.Web);

	[Fact]
	public void GameJsonPreservesDecimalPrecisionAndDistinguishesMissingMetricsFromZero()
	{
		const decimal visitsDelta = 1234567890.123456789012345678m;
		var game = new GameListItemDto(
			1, "Example", "Developer", null, null, visitsDelta, 0,
			null, 0m, null, "insufficient_history", "low");

		string json = JsonSerializer.Serialize(game, s_options);
		using var document = JsonDocument.Parse(json);
		JsonElement root = document.RootElement;

		Assert.Equal(visitsDelta, root.GetProperty("visitsDelta7d").GetDecimal());
		Assert.Equal(JsonValueKind.Null, root.GetProperty("popularityScore").ValueKind);
		Assert.Equal(JsonValueKind.Null, root.GetProperty("opportunityScore").ValueKind);
		Assert.Equal(0m, root.GetProperty("growthScore").GetDecimal());
		Assert.Equal(0, root.GetProperty("ccuNow").GetInt32());
		Assert.Equal(game, JsonSerializer.Deserialize<GameListItemDto>(json, s_options));
	}

	[Fact]
	public void ObservationJsonRoundTripPreservesUtcInstantsAndProvenance()
	{
		var startUtc = new DateTime(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc);
		var endUtc = startUtc.AddHours(1);
		var observation = new ObservationDto(
			"roblox", "1", "game", "visits", 1234567890.123456789012345678m,
			"count", startUtc, endUtc, endUtc, endUtc.AddSeconds(4),
			null, null, "observed", "https://example.test/observations/1", "1.0.0");

		string json = JsonSerializer.Serialize(observation, s_options);
		using var document = JsonDocument.Parse(json);
		foreach (string propertyName in new[] { "windowStartUtc", "windowEndUtc", "observedAtUtc", "collectedAtUtc" })
		{
			Assert.EndsWith("Z", document.RootElement.GetProperty(propertyName).GetString());
		}

		ObservationDto restored = Assert.IsType<ObservationDto>(JsonSerializer.Deserialize<ObservationDto>(json, s_options));
		Assert.Equal(observation, restored);
		Assert.Equal(DateTimeKind.Utc, restored.WindowStartUtc.Kind);
		Assert.Equal(DateTimeKind.Utc, restored.WindowEndUtc.Kind);
		Assert.Equal(DateTimeKind.Utc, restored.ObservedAtUtc.Kind);
		Assert.Equal(DateTimeKind.Utc, restored.CollectedAtUtc.Kind);
	}
}
