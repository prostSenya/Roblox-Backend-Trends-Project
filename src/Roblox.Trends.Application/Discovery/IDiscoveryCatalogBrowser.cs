namespace Roblox.Trends.Application.Discovery;

public interface IDiscoveryCatalogBrowser
{
    Task<DiscoveryBrowsePage> BrowseAsync(DiscoveryBrowseFilter filter, CancellationToken cancellationToken);
}
