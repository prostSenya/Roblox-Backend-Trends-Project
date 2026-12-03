using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Worker;

public static class UniverseScanSettings
{
	public static UniverseScanOptions Read(IConfiguration configuration, WorkerSettings worker)
	{
		var options = new UniverseScanOptions
		{
			Enabled = worker.EnableUniverseScan,
			StartingUniverseId = configuration.GetValue<long?>("Roblox:UniverseScan:StartingUniverseId"),
			MaximumBatchesPerDay = configuration.GetValue<int?>("Roblox:UniverseScan:MaximumBatchesPerDay") ?? 2000,
			MaximumRecheckBatchesPerDay = configuration.GetValue<int?>("Roblox:UniverseScan:MaximumRecheckBatchesPerDay") ?? 100,
			EmptyBatchesBeforePause = configuration.GetValue<int?>("Roblox:UniverseScan:EmptyBatchesBeforePause") ?? 4,
			RecheckDays = configuration.GetValue<int?>("Roblox:UniverseScan:RecheckDays") ?? 7
		};
		options.Validate();
		return options;
	}
}
