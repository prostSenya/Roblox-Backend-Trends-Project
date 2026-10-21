using System.Net;
using System.Net.Http.Json;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class MetadataClassificationApiTests(DevelopmentApiFactory factory) : IClassFixture<DevelopmentApiFactory>
{
	[Theory]
	[InlineData("game", "1", "social_format", "cooperative", HttpStatusCode.ServiceUnavailable)]
	[InlineData("game", "1", "social_format", "unknown", HttpStatusCode.BadRequest)]
	[InlineData("external_entity", "10000000-0000-0000-0000-000000000001", "social_format", "solo", HttpStatusCode.BadRequest)]
	[InlineData("game", "1", "owner_group", "verified-a", HttpStatusCode.ServiceUnavailable)]
	[InlineData("game", "1", "owner_group", "Display Name", HttpStatusCode.BadRequest)]
	[InlineData("game", "1", "owner_group", "UPPERCASE", HttpStatusCode.BadRequest)]
	[InlineData("external_entity", "10000000-0000-0000-0000-000000000001", "owner_group", "verified-a", HttpStatusCode.BadRequest)]
	[InlineData("external_entity", "10000000-0000-0000-0000-000000000001", "origin_group", "verified-a", HttpStatusCode.ServiceUnavailable)]
	public async Task NewEditorialTypesValidateExactTargetAndCanonicalValueBeforeStorage(string kind, string id, string type,
		string value, HttpStatusCode expected)
	{
		using var client = factory.CreateClient();
		using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/classifications/proposals",
			new ClassificationProposalRequestDto(kind, id, type, value, "Reviewed source evidence"));
		Assert.Equal(expected, response.StatusCode);
	}

	[Fact]
	public async Task AnomalyProposalRequiresExplicitWindowAndCannotSmuggleScopeIntoOtherTypes()
	{
		DateTime end = new(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc);
		using var client = factory.CreateClient();
		var request = new ClassificationProposalRequestDto("game", "1", "anomaly_review", "confirmed_change", "Compared counters");
		Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/classifications/proposals", request)).StatusCode);
		request = request with { EvidenceField = "visits_velocity_change", EvidenceObservedAtUtc = end, EvidenceWindowStartUtc = end.AddDays(-7) };
		Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/v1/classifications/proposals", request)).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/classifications/proposals", request with { LabelType = "theme", LabelValue = "space" })).StatusCode);
	}
}
