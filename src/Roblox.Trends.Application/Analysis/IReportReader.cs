using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Analysis;

public interface IReportReader
{
	Task<BackendResult<ReportPageDto>> ReadAsync(ReportListQuery query, CancellationToken cancellationToken);
}
