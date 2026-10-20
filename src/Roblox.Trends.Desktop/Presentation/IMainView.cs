using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Contracts;
using Roblox.Trends.Desktop.Networking;

namespace Roblox.Trends.Desktop.Presentation;

internal interface IMainView
{
    event Action<ShellSection>? SectionRequested;

    event Action<ulong>? GameRequested;

    event Action? BackRequested;

    event Action? BackendCheckRequested;
    event Action<DiscoveryBrowseFilter>? CatalogFiltersRequested;
    event Action<int>? CatalogPageRequested;
    event Action? CatalogRefreshRequested;
    event Action<int>? HistoryPeriodRequested;

    DiscoveryBrowseFilter CatalogFilter { get; }
    void ShowCatalogLoading();
    void ShowCatalogPage(DiscoveryBrowsePage page);
    void ShowCatalogError(string message);
    void ShowGameMetadata(ApiReadResult<GameDetailsDto> metadata);
    void ShowGameOrigins(ApiReadResult<DiscoveryOriginsResponse> origins);
    void ShowGameGrowth(ApiReadResult<GameGrowthReport> growth);
    void ShowHistoryLoading(int days);
    void ShowGameHistory(ApiReadResult<MetricHistorySeries> ccu, ApiReadResult<MetricHistorySeries> visits, int days);

    void ShowBackendProfile(string profileName, string baseUrl);

    void ShowBackendChecking();

    void ShowBackendCheck(BackendProbeResult result);

    void ShowNavigation(ShellNavigation navigation);
}
