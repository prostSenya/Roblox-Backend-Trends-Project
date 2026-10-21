using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Infrastructure.Persistence;

internal static class DiscoveryWorkIdentity
{
	public static string Hash(params string[] parts) =>
		Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", parts.Select(value => $"{value.Length}:{value}"))))).ToLowerInvariant();

	public static Guid WorkId(DiscoveryWorkRequest request)
	{
		string hash = Hash(request.Plan.PlanKey, request.WorkKey);
		return new Guid(Convert.FromHexString(hash[..32]));
	}

	public static string PathKey(DiscoveryWorkRequest request) =>
		Hash(request.PathJson, request.SeedUniverseId?.ToString() ?? "unknown", request.Depth.ToString());

	public static void Validate(DiscoveryWorkRequest request)
	{
		ArgumentNullException.ThrowIfNull(request);
		Validate(request.Plan);
		if (request.WorkKey.Length is < 1 or > 512 || request.RouteKey.Length is < 1 or > 128
			|| request.RequestJson.Length is < 2 or > 8192 || request.PathJson.Length is < 2 or > 8192
			|| request.Depth is < 0 or > 32 || request.SeedUniverseId is <= 0
			|| request.Priority is < -100 or > 100)
			throw new ArgumentException("Invalid finite discovery work request.", nameof(request));
		ValidateJson(request.RequestJson);
		ValidateJson(request.PathJson);
	}

	public static void Validate(DiscoveryWorkPlan plan)
	{
		ArgumentNullException.ThrowIfNull(plan);
		if (string.IsNullOrWhiteSpace(plan.PlanKey) || plan.PlanKey.Length > 128
			|| string.IsNullOrWhiteSpace(plan.PlanVersion) || plan.PlanVersion.Length > 128
			|| plan.SourceId is not ("roblox_search" or "roblox_recommendations" or "roblox_developer")
			|| plan.ExpiresAtUtc.Kind != DateTimeKind.Utc
			|| plan.MaximumWorkItems is < 1 or > 10000 || plan.MaximumPathsPerWork is < 1 or > 16)
		{
			throw new ArgumentException("Invalid finite discovery plan.", nameof(plan));
		}
	}

	private static void ValidateJson(string json)
	{
		using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 24 });
	}
}
