using System.Text.Json;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

public sealed class RobloxDiscoveryJobHandler(IRobloxChartsSource source, IRobloxDiscoveryRunStore runs)
{
	public async Task<bool> ExecuteAsync(JobLease job, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(job);
		if (job.JobType != RobloxDiscoveryJobs.JobType || job.SourceId != "roblox" || IsValidPayload(job.PayloadJson) == false)
		{
			throw new JobExecutionException("invalid_roblox_discovery_job");
		}
		RobloxDiscoveryRunDto run = await source.DiscoverAsync(job.JobId, cancellationToken);
		return await runs.SaveAndCompleteAsync(job.JobId, job.LeaseToken, run, cancellationToken);
	}

	private static bool IsValidPayload(string payload)
	{
		if (payload.Length > 1024) { return false; }
		try
		{
			using JsonDocument document = JsonDocument.Parse(payload);
			JsonElement root = document.RootElement;
			return root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == 3
				&& root.TryGetProperty("country", out JsonElement country) && country.ValueKind == JsonValueKind.String && country.GetString() == "all"
				&& root.TryGetProperty("device", out JsonElement device) && device.ValueKind == JsonValueKind.String && device.GetString() == "all"
				&& root.TryGetProperty("sortIds", out JsonElement sorts) && sorts.ValueKind == JsonValueKind.Array && sorts.GetArrayLength() == 2
				&& sorts[0].ValueKind == JsonValueKind.String && sorts[0].GetString() == "top-trending"
				&& sorts[1].ValueKind == JsonValueKind.String && sorts[1].GetString() == "up-and-coming";
		}
		catch (JsonException) { return false; }
	}
}
