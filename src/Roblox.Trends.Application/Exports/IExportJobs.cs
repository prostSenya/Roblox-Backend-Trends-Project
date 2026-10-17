using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Exports;

public interface IExportJobs
{
	Task<BackendResult<ExportJobAcceptedDto>> CreateGoogleDriveAsync(Guid reportId, string format, CancellationToken cancellationToken);
	Task<BackendResult<ExportJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken);
}
