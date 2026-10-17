using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Analysis;

public interface IAnalysisInputReader
{
	Task<AnalysisInput> ReadAsync(AnalysisJobRequestDto request, CancellationToken cancellationToken);
}
