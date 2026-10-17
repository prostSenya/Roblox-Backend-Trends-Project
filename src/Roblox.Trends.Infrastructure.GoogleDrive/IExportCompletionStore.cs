using Roblox.Trends.Application.Jobs;

namespace Roblox.Trends.Infrastructure.GoogleDrive;

public interface IExportCompletionStore
{
	Task<bool> CompleteAsync(JobLease lease, Guid reportId, string fileUrl, CancellationToken cancellationToken);
}
