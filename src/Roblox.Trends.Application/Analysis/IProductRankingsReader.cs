using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Analysis;

public interface IProductRankingsReader
{
	Task<BackendResult<ProductGameRankingPageDto>> ReadGamesAsync(Guid snapshotId, ProductGameRankingQuery query, CancellationToken cancellationToken);
	Task<BackendResult<ProductLabelRankingPageDto>> ReadLabelsAsync(Guid snapshotId, ProductLabelRankingQuery query, CancellationToken cancellationToken);
}
