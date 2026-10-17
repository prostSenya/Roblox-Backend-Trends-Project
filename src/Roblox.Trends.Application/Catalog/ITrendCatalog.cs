using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;

namespace Roblox.Trends.Application.Catalog;

public interface ITrendCatalog
{
	Task<BackendResult<PagedResult<GameListItemDto>>> GetGamesAsync(GameQuery query, CancellationToken cancellationToken);
	Task<BackendResult<GameDetailsDto>> GetGameAsync(UniverseId universeId, CancellationToken cancellationToken);
	Task<BackendResult<PagedResult<MechanicRowDto>>> GetMechanicsAsync(PageQuery query, CancellationToken cancellationToken);
	Task<BackendResult<PagedResult<ThemeRowDto>>> GetThemesAsync(PageQuery query, CancellationToken cancellationToken);
}
