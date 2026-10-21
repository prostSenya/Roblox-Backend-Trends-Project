using System.Text.Json;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Contracts.Tests;

public sealed class MetadataCompatibilityTests
{
	private static readonly JsonSerializerOptions s_options = new(JsonSerializerDefaults.Web);

	[Fact]
	public void LegacyContentJsonRetainsExactBytesWhenNewMetadataIsUnknown()
	{
		const string original = """
			{"id":"10000000-0000-0000-0000-000000000001","sourceId":"youtube","externalEntityId":"AbCdEfGhI_1","entityKind":"video","title":"Legacy video","url":null,"persistedAtUtc":"2026-10-21T00:00:00Z","expiresAtUtc":"2026-10-22T00:00:00Z","publishedAtUtc":null,"channelId":null,"metadataObservedAtUtc":null,"metadataProvenance":null}
			""";
		ExternalContentDto dto = JsonSerializer.Deserialize<ExternalContentDto>(original, s_options)!;
		Assert.Null(dto.Description);
		Assert.Null(dto.Tags);
		Assert.Null(dto.DurationSeconds);
		Assert.Equal(original, JsonSerializer.Serialize(dto, s_options));
		ExternalContentDto knownZero = dto with { Description = "", Tags = [], DurationSeconds = 0 };
		using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(knownZero, s_options));
		Assert.Equal("", json.RootElement.GetProperty("description").GetString());
		Assert.Equal(0, json.RootElement.GetProperty("tags").GetArrayLength());
		Assert.Equal(0, json.RootElement.GetProperty("durationSeconds").GetInt64());
	}

	[Fact]
	public void LegacyProposalAndEvidenceKeepTheirWireShapeWhileNewAnomalyScopeRoundTrips()
	{
		const string original = """
			{"targetKind":"game","targetId":"1","labelType":"mechanic","labelValue":"tycoon","reason":"Reviewed gameplay"}
			""";
		ClassificationProposalRequestDto old = JsonSerializer.Deserialize<ClassificationProposalRequestDto>(original, s_options)!;
		Assert.Equal(original, JsonSerializer.Serialize(old, s_options));
		DateTime end = new(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc);
		ClassificationProposalRequestDto scoped = old with { LabelType = "anomaly_review", LabelValue = "confirmed_change",
			EvidenceField = "visits_velocity_change", EvidenceObservedAtUtc = end, EvidenceWindowStartUtc = end.AddDays(-7) };
		Assert.Equal(scoped, JsonSerializer.Deserialize<ClassificationProposalRequestDto>(JsonSerializer.Serialize(scoped, s_options), s_options));
		ClassificationEvidenceDto evidence = new("manual_proposal", "manual-v1", "Compared counters", "Game", end,
			EvidenceField: scoped.EvidenceField, EvidenceObservedAtUtc: end, EvidenceWindowStartUtc: scoped.EvidenceWindowStartUtc);
		Assert.Equal(evidence, JsonSerializer.Deserialize<ClassificationEvidenceDto>(JsonSerializer.Serialize(evidence, s_options), s_options));
	}
}
