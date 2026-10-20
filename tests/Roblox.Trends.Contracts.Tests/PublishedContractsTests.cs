using System.Reflection;
using System.Text.Json;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class PublishedContractsTests
{
	private static readonly Assembly s_contracts = typeof(GameDetailsDto).Assembly;
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

	[Fact]
	public void GrowthPayloadCanBeConsumedUsingOnlyThePublishedContractsAssembly()
	{
		const string payload = """
			{"universeId":700,"policyVersion":"server-policy","asOfUtc":"2026-10-20T12:00:00Z",
			 "ccu":{"metric":"ccu","unit":"concurrent_players","asOfUtc":"2026-10-20T12:00:00Z",
			 "latestAtUtc":"2026-10-20T11:00:00Z","latestValue":0,"latestUnavailableReason":null,
			 "sincePreviousSample":null,"windows":[]},"visits":null,
			 "qualificationStatus":"undetermined","qualificationReason":"insufficient_history","qualification":null}
			""";

		JsonElement result = RoundTrip("Roblox.Trends.Application.Growth.GameGrowthReport", payload);

		Assert.Equal(700, result.GetProperty("universeId").GetInt64());
		Assert.Equal(0, result.GetProperty("ccu").GetProperty("latestValue").GetDecimal());
		Assert.Equal(JsonValueKind.Null, result.GetProperty("qualification").ValueKind);
		Assert.Equal("insufficient_history", result.GetProperty("qualificationReason").GetString());
	}

	[Fact]
	public void DiscoveryProvenancePayloadRetainsTypedIdentityAndContext()
	{
		const string payload = """
			{"universeId":700,"items":[{"universeId":700,"sourceId":"roblox_developer","originKey":"creator:42:700",
			 "fetchedAtUtc":"2026-10-20T12:00:00Z","evidenceJson":"{\"creatorId\":42}","runId":null,
			 "workId":null,"queryText":null,"generatorVersion":null,"seedUniverseId":701,"pathJson":null,
			 "depth":0,"position":1,"requestedContextJson":"{\"country\":\"all\"}","appliedContextJson":null}],
			 "moreMayExist":false,"note":"retained evidence"}
			""";

		JsonElement result = RoundTrip("Roblox.Trends.Application.Discovery.DiscoveryOriginsResponse", payload);

		JsonElement origin = result.GetProperty("items")[0];
		Assert.Equal("roblox_developer", origin.GetProperty("sourceId").GetString());
		Assert.Equal("{\"creatorId\":42}", origin.GetProperty("evidenceJson").GetString());
		Assert.Equal("{\"country\":\"all\"}", origin.GetProperty("requestedContextJson").GetString());
		Assert.Equal(JsonValueKind.Null, origin.GetProperty("appliedContextJson").ValueKind);
	}

	[Fact]
	public void RuntimePayloadPreservesInstanceEvidenceAndIndependentReadiness()
	{
		const string payload = """
			{"observedAtUtc":"2026-10-20T12:00:00Z","coverage":"partial","policyVersion":"server-runtime",
			 "profileScope":"configured_database","partialReasonCodes":["ownership_unknown"],"components":[{
			 "role":"collection","sourceId":"roblox","expected":null,"processState":"fresh","evidenceKind":"heartbeat",
			 "stateReason":"recent_pulse","lastHeartbeatUtc":"2026-10-20T11:59:50Z","lastSuccessfulWorkUtc":null,
			 "lastSuccessfulObservationUtc":null,"nextDueAtUtc":null,"instanceId":"11111111-1111-1111-1111-111111111111",
			 "readiness":"unknown","heartbeatAgeSeconds":10,"heartbeatThresholdSeconds":90,"lastErrorCode":null}]}
			""";

		JsonElement result = RoundTrip("Roblox.Trends.Application.Monitoring.MonitoringRuntimeReport", payload);

		JsonElement component = result.GetProperty("components")[0];
		Assert.Equal("11111111-1111-1111-1111-111111111111", component.GetProperty("instanceId").GetString());
		Assert.Equal("unknown", component.GetProperty("readiness").GetString());
		Assert.Equal(JsonValueKind.Null, component.GetProperty("expected").ValueKind);
		Assert.Equal(JsonValueKind.Null, component.GetProperty("lastSuccessfulObservationUtc").ValueKind);
	}

	[Fact]
	public void ResearchFeedPayloadRetainsUnavailableGrowthAndResearchCautions()
	{
		const string payload = """
			{"status":"partial","metric":"visits","days":3,"historyDays":30,"generatedAtUtc":"2026-10-20T12:00:00Z",
			 "policyVersion":"feed-v1","opportunityPolicyVersion":"triage-v1","combinationPolicyVersion":"pairs-v1",
			 "lifecyclePolicyVersion":"lifecycle-v1","membershipScope":"accepted_only","totalEligibleFindings":1,
			 "returnedItems":1,"truncated":false,"researchNowLabels":0,"candidatePairs":0,"watchItems":1,
			 "recentObservedTransitions":0,"items":[{"id":"mechanic:survival","kind":"label","priority":"watch",
			 "sourceStatus":"insufficient","labelType":"mechanic","label":"survival","mechanic":null,"theme":null,
			 "suggestedAction":"collect_more_evidence","games":3,"eligibleGames":0,"risingGames":0,"recentGames":1,
			 "medianGrowthPercent":null,"lastCapturedStage":null,"recentObservedTransition":null,"exampleUniverseIds":[700],
			 "evidence":[],"blockingReasons":["insufficient_history"],"cautions":["research_only"]}],
			 "cautions":["not_a_forecast"]}
			""";

		JsonElement result = RoundTrip("Roblox.Trends.Application.Mechanics.TrendDiscoveryFeedReport", payload);

		JsonElement item = result.GetProperty("items")[0];
		Assert.Equal(JsonValueKind.Null, item.GetProperty("medianGrowthPercent").ValueKind);
		Assert.Equal("insufficient_history", item.GetProperty("blockingReasons")[0].GetString());
		Assert.Equal("research_only", item.GetProperty("cautions")[0].GetString());
		Assert.Equal("not_a_forecast", result.GetProperty("cautions")[0].GetString());
	}

	[Theory]
	[InlineData("Roblox.Trends.Application.Discovery.DiscoveryBrowsePage")]
	[InlineData("Roblox.Trends.Application.Discovery.DiscoveryCandidatesPage")]
	[InlineData("Roblox.Trends.Application.Discovery.RetainedCatalogCountsResponse")]
	[InlineData("Roblox.Trends.Application.Discovery.DiscoveryPlanStatusResponse")]
	[InlineData("Roblox.Trends.Application.Growth.GrowthHistoryPage")]
	[InlineData("Roblox.Trends.Application.Growth.GrowthRankingPage")]
	[InlineData("Roblox.Trends.Application.Growth.GameGrowthCard")]
	[InlineData("Roblox.Trends.Application.Monitoring.ChartsMonitoringStatus")]
	[InlineData("Roblox.Trends.Application.Monitoring.CandidateMonitoringStatus")]
	[InlineData("Roblox.Trends.Application.Monitoring.CandidateGameMonitoringStatus")]
	[InlineData("Roblox.Trends.Application.Monitoring.RetainedQualificationSummary")]
	[InlineData("Roblox.Trends.Application.Monitoring.MonitoringJobsPage")]
	[InlineData("Roblox.Trends.Application.Monitoring.MonitoringJobsSummary")]
	[InlineData("Roblox.Trends.Application.Monitoring.MonitoringCatalogCoverage")]
	[InlineData("Roblox.Trends.Application.Monitoring.MonitoringFreshnessPage")]
	[InlineData("Roblox.Trends.Application.Monitoring.MonitoringEventPage")]
	[InlineData("Roblox.Trends.Application.Monitoring.MonitoringAlertsPage")]
	[InlineData("Roblox.Trends.Application.Monitoring.MonitoringAlertDetail")]
	[InlineData("Roblox.Trends.Application.Monitoring.MonitoredGamesPage")]
	[InlineData("Roblox.Trends.Application.Monitoring.SchedulerControlState")]
	[InlineData("Roblox.Trends.Application.Monitoring.SchedulerControlUpdate")]
	[InlineData("Roblox.Trends.Application.Mechanics.LabelTrendReport")]
	[InlineData("Roblox.Trends.Application.Mechanics.EarlySignalReport")]
	[InlineData("Roblox.Trends.Application.Mechanics.TrendLifecycleReport")]
	[InlineData("Roblox.Trends.Application.Mechanics.TrendOpportunityReport")]
	[InlineData("Roblox.Trends.Application.Mechanics.MechanicThemeCombinationReport")]
	public void EveryExistingApiFamilyHasASelfContainedPublicWireContract(string typeName)
	{
		Type type = Assert.IsAssignableFrom<Type>(s_contracts.GetType(typeName));
		Assert.True(type.IsPublic);
		Assert.All(type.GetProperties(), property => AssertWireType(property.PropertyType));
	}

	[Fact]
	public void PublicPackageExposesDataWithoutServerAlgorithmsOrServiceInterfaces()
	{
		Assert.DoesNotContain(s_contracts.GetReferencedAssemblies(), reference =>
			reference.Name?.StartsWith("Roblox.Trends.", StringComparison.Ordinal) == true);
		Assert.DoesNotContain(s_contracts.GetExportedTypes(), type => type.IsInterface || type.IsAbstract);
		Assert.DoesNotContain(s_contracts.GetExportedTypes(), type =>
			type.Name.Contains("Evaluator", StringComparison.Ordinal) || type.Name.Contains("Calculator", StringComparison.Ordinal)
			|| type.Name.EndsWith("Policy", StringComparison.Ordinal));
	}

	private static void AssertWireType(Type type)
	{
		if (type.IsArray)
		{
			AssertWireType(type.GetElementType()!);
			return;
		}
		if (type.IsGenericType)
		{
			Assert.All(type.GetGenericArguments(), AssertWireType);
		}
		if (type.Namespace?.StartsWith("Roblox.Trends.", StringComparison.Ordinal) == true)
		{
			Assert.Equal(s_contracts, type.Assembly);
		}
	}

	private static JsonElement RoundTrip(string typeName, string payload)
	{
		Type type = Assert.IsAssignableFrom<Type>(s_contracts.GetType(typeName));
		object value = Assert.IsAssignableFrom<object>(JsonSerializer.Deserialize(payload, type, s_json));
		return JsonSerializer.SerializeToElement(value, type, s_json);
	}
}
