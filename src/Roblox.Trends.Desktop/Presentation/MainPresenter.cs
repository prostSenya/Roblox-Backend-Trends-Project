using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Contracts;
using Roblox.Trends.Desktop.Configuration;
using Roblox.Trends.Desktop.Networking;

namespace Roblox.Trends.Desktop.Presentation;

internal sealed class MainPresenter(
    IMainView view,
    IBackendProbe backendProbe,
    IDiscoveryCatalogClient catalogClient,
    IOptions<BackendOptions> backendOptions,
    ILogger<MainPresenter> logger) : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _probeCancellation;
    private CancellationTokenSource? _catalogCancellation;
    private CancellationTokenSource? _detailCancellation;
    private CancellationTokenSource? _historyCancellation;
    private ShellNavigation _navigation = new(ShellSection.Overview);
    private bool _catalogLoaded;
    private bool _initialized;
    private bool _disposed;
    private long _probeRevision;
    private long _catalogRevision;
    private long _detailRevision;
    private long _historyRevision;
    private DiscoveryBrowseFilter? _lastFilter;

    public void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        view.SectionRequested += OnSectionRequested;
        view.GameRequested += OnGameRequested;
        view.BackRequested += OnBackRequested;
        view.BackendCheckRequested += OnBackendCheckRequested;
        view.CatalogFiltersRequested += OnCatalogFiltersRequested;
        view.CatalogPageRequested += OnCatalogPageRequested;
        view.CatalogRefreshRequested += OnCatalogRefreshRequested;
        view.HistoryPeriodRequested += OnHistoryPeriodRequested;
        BackendOptions options = backendOptions.Value;
        view.ShowBackendProfile(options.ProfileName, options.BaseUrl);
        view.ShowNavigation(_navigation);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        _probeCancellation?.Cancel();
        _catalogCancellation?.Cancel();
        _detailCancellation?.Cancel();
        _historyCancellation?.Cancel();
        if (_initialized)
        {
            view.SectionRequested -= OnSectionRequested;
            view.GameRequested -= OnGameRequested;
            view.BackRequested -= OnBackRequested;
            view.BackendCheckRequested -= OnBackendCheckRequested;
            view.CatalogFiltersRequested -= OnCatalogFiltersRequested;
            view.CatalogPageRequested -= OnCatalogPageRequested;
            view.CatalogRefreshRequested -= OnCatalogRefreshRequested;
            view.HistoryPeriodRequested -= OnHistoryPeriodRequested;
        }
        _lifetime.Dispose();
    }

    private void OnBackendCheckRequested() => _ = CheckBackendAsync();

    private async Task CheckBackendAsync()
    {
        _probeCancellation?.Cancel();
        CancellationTokenSource current = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _probeCancellation = current;
        long revision = ++_probeRevision;
        view.ShowBackendChecking();
        try
        {
            BackendProbeResult result = await backendProbe.CheckAsync(current.Token);
            if (!_disposed && revision == _probeRevision && !current.IsCancellationRequested)
                view.ShowBackendCheck(result);
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unexpected readiness probe error");
            if (!_disposed && revision == _probeRevision && !current.IsCancellationRequested)
                view.ShowBackendCheck(new BackendProbeResult(BackendProbeState.UnexpectedResponse,
                    DateTimeOffset.UtcNow, null, "Ошибка проверки API. Подробности в Debug Output."));
        }
        finally
        {
            if (ReferenceEquals(_probeCancellation, current)) _probeCancellation = null;
            current.Dispose();
        }
    }

    private void OnSectionRequested(ShellSection section) => Navigate(new ShellNavigation(section));

    private void OnGameRequested(ulong id)
    {
        if (id == 0 || id > (ulong)long.MaxValue) return;
        if (_navigation.IsGameDetail && _navigation.GameId == id)
        {
            view.ShowNavigation(_navigation); // reset/loading before refresh
            _ = LoadGameAsync((long)id);
        }
        else
        {
            Navigate(new ShellNavigation(ShellSection.Games, id));
        }
    }

    private void OnBackRequested()
    {
        if (_navigation.IsGameDetail) Navigate(new ShellNavigation(ShellSection.Games));
    }

    private void OnCatalogFiltersRequested(DiscoveryBrowseFilter filter)
    {
        if (_navigation is { Section: ShellSection.Games, IsGameDetail: false })
            _ = LoadCatalogAsync(filter);
    }

    private void OnCatalogPageRequested(int page)
    {
        if (page is < 1 or > 10000 || _navigation is not { Section: ShellSection.Games, IsGameDetail: false }) return;
        _ = LoadCatalogAsync((_lastFilter ?? view.CatalogFilter) with { Page = page });
    }

    private void OnCatalogRefreshRequested()
    {
        if (_navigation is { Section: ShellSection.Games, IsGameDetail: false })
            _ = LoadCatalogAsync(_lastFilter ?? view.CatalogFilter);
    }

    private void OnHistoryPeriodRequested(int days)
    {
        if (days is not (1 or 7 or 30) || !_navigation.IsGameDetail) return;
        _ = LoadHistoryAsync((long)_navigation.GameId!.Value, days);
    }

    private async Task LoadCatalogAsync(DiscoveryBrowseFilter filter)
    {
        _catalogCancellation?.Cancel();
        _lastFilter = filter;
        _catalogLoaded = false;
        CancellationTokenSource current = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _catalogCancellation = current;
        long revision = ++_catalogRevision;
        view.ShowCatalogLoading();
        try
        {
            ApiReadResult<DiscoveryBrowsePage> result = await catalogClient.BrowseAsync(filter, current.Token);
            if (_disposed || current.IsCancellationRequested || revision != _catalogRevision ||
                _navigation is not { Section: ShellSection.Games, IsGameDetail: false }) return;

            if (result is { State: ApiReadState.Success, Value: { } page }
                && page.Items is not null && page.Filter is not null && page.Total >= 0
                && page.Filter.Page == filter.Page && page.Filter.PageSize == filter.PageSize)
            {
                _lastFilter = filter;
                _catalogLoaded = true;
                view.ShowCatalogPage(page);
            }
            else
            {
                _catalogLoaded = false;
                view.ShowCatalogError(result.State == ApiReadState.Success
                    ? "Некорректный формат серверной страницы каталога."
                    : Describe(result.State, result.HttpStatus, result.Error, result.CorrelationId));
            }
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unexpected catalog error for page {Page}", filter.Page);
            if (!_disposed && !current.IsCancellationRequested && revision == _catalogRevision)
            {
                _catalogLoaded = false;
                view.ShowCatalogError("Неожиданная ошибка загрузки каталога. Подробности в Debug Output.");
            }
        }
        finally
        {
            if (ReferenceEquals(_catalogCancellation, current)) _catalogCancellation = null;
            current.Dispose();
        }
    }

    private async Task LoadGameAsync(long id)
    {
        _detailCancellation?.Cancel();
        CancellationTokenSource current = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _detailCancellation = current;
        long revision = ++_detailRevision;
        _ = LoadHistoryAsync(id, 7);
        try
        {
            // A retained Discovery game may not exist in the older analysis catalog.
            Task<ApiReadResult<GameDetailsDto>> details = catalogClient.GetGameAsync(id, current.Token);
            Task<ApiReadResult<DiscoveryOriginsResponse>> origins = catalogClient.GetOriginsAsync(id, current.Token);
            Task<ApiReadResult<GameGrowthReport>> growth = catalogClient.GetGrowthAsync(id, current.Token);
            await Task.WhenAll(details, origins, growth);
            if (_disposed || current.IsCancellationRequested || revision != _detailRevision ||
                !_navigation.IsGameDetail || _navigation.GameId != (ulong)id) return;
            view.ShowGameMetadata(await details);
            view.ShowGameOrigins(await origins);
            view.ShowGameGrowth(await growth);
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unexpected game detail error for {UniverseId}", id);
            if (!_disposed && !current.IsCancellationRequested && revision == _detailRevision)
            {
                var error = new ApiReadResult<GameDetailsDto>(ApiReadState.InvalidPayload,
                    Error: "Неожиданная ошибка при загрузке. См. Debug Output.");
                view.ShowGameMetadata(error);
                view.ShowGameOrigins(new ApiReadResult<DiscoveryOriginsResponse>(ApiReadState.InvalidPayload,
                    Error: "Неожиданная ошибка при загрузке."));
                view.ShowGameGrowth(new ApiReadResult<GameGrowthReport>(ApiReadState.InvalidPayload,
                    Error: "Неожиданная ошибка при загрузке."));
            }
        }
        finally
        {
            if (ReferenceEquals(_detailCancellation, current)) _detailCancellation = null;
            current.Dispose();
        }
    }

    private async Task LoadHistoryAsync(long id, int days)
    {
        _historyCancellation?.Cancel();
        CancellationTokenSource current = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _historyCancellation = current;
        long revision = ++_historyRevision;
        view.ShowHistoryLoading(days);
        try
        {
            Task<ApiReadResult<MetricHistorySeries>> ccu = ReadMetricHistoryAsync(id, "ccu", days, current.Token);
            Task<ApiReadResult<MetricHistorySeries>> visits = ReadMetricHistoryAsync(id, "visits", days, current.Token);
            await Task.WhenAll(ccu, visits);
            if (_disposed || current.IsCancellationRequested || revision != _historyRevision ||
                !_navigation.IsGameDetail || _navigation.GameId != (ulong)id) return;
            view.ShowGameHistory(await ccu, await visits, days);
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read history for {UniverseId}", id);
            if (!_disposed && !current.IsCancellationRequested && revision == _historyRevision)
            {
                var failure = new ApiReadResult<MetricHistorySeries>(ApiReadState.InvalidPayload,
                    Error: "Ошибка чтения истории. Подробности в Debug Output.");
                view.ShowGameHistory(failure, failure, days);
            }
        }
        finally
        {
            if (ReferenceEquals(_historyCancellation, current)) _historyCancellation = null;
            current.Dispose();
        }
    }

    private async Task<ApiReadResult<MetricHistorySeries>> ReadMetricHistoryAsync(
        long id, string metric, int days, CancellationToken cancellationToken)
    {
        // Bounded by three server pages of 100 points. No unbounded client crawl.
        var points = new List<GrowthHistoryPoint>(300);
        DateTime? asOf = null;
        DateTime? beforeTime = null;
        Guid? beforeId = null;
        bool more = false;
        DateTime cutoff = DateTime.UtcNow.AddDays(-days);
        for (int page = 0; page < 3; page++)
        {
            ApiReadResult<GrowthHistoryPage> result = await catalogClient.GetHistoryAsync(
                id, metric, asOf, beforeTime, beforeId, cancellationToken);
            if (result.State != ApiReadState.Success || result.Value is not { } history)
                return new ApiReadResult<MetricHistorySeries>(result.State,
                    HttpStatus: result.HttpStatus, Error: result.Error, CorrelationId: result.CorrelationId);
            if (history.UniverseId != id || history.Metric != metric || history.Items is null ||
                history.Items.Count > 100 || history.AsOfUtc.Kind != DateTimeKind.Utc)
                return new ApiReadResult<MetricHistorySeries>(ApiReadState.InvalidPayload,
                    Error: "История содержит некорректные идентификаторы/параметры.");
            asOf ??= history.AsOfUtc;
            cutoff = asOf.Value.AddDays(-days);
            points.AddRange(history.Items);
            more = history.NextBeforeObservedAtUtc.HasValue && history.NextBeforeId.HasValue;
            if (!more || history.Items.Count == 0 || history.Items.Min(p => p.ObservedAtUtc) <= cutoff) break;
            beforeTime = history.NextBeforeObservedAtUtc;
            beforeId = history.NextBeforeId;
        }
        bool truncated = more && points.Count > 0 && points.Min(p => p.ObservedAtUtc) > cutoff;
        return new ApiReadResult<MetricHistorySeries>(ApiReadState.Success,
            new MetricHistorySeries(metric, asOf ?? DateTime.UtcNow, points, truncated));
    }

    private void Navigate(ShellNavigation next)
    {
        if (_navigation == next) return;
        _navigation = next;
        if (next.IsGameDetail)
        {
            _catalogCancellation?.Cancel();
            _detailCancellation?.Cancel();
            _historyCancellation?.Cancel();
        }
        else
        {
            _detailCancellation?.Cancel();
            _historyCancellation?.Cancel();
            if (next.Section != ShellSection.Games) _catalogCancellation?.Cancel();
        }
        view.ShowNavigation(next);
        if (next.IsGameDetail)
            _ = LoadGameAsync((long)next.GameId!.Value);
        else if (next.Section == ShellSection.Games && !_catalogLoaded)
            _ = LoadCatalogAsync(_lastFilter ?? view.CatalogFilter);
        logger.LogDebug("Shell navigation: {Section} {GameId}", next.Section, next.GameId);
    }

    private static string Describe(ApiReadState state, int? code, string? error, string? correlationId)
    {
        string summary = state switch
        {
            ApiReadState.Offline => "Нет соединения с backend. Запустите API.",
            ApiReadState.TimedOut => "Превышено время ожидания ответа API.",
            ApiReadState.Unauthorized => "API запросил авторизацию; защищённая сессия клиента пока не реализована.",
            ApiReadState.NotFound => "Маршрут каталога отсутствует в запущенной версии backend.",
            ApiReadState.Expired => "Данные больше не доступны (410).",
            ApiReadState.ServerError => "Ошибка backend; проверьте состояние сервера и PostgreSQL.",
            ApiReadState.InvalidPayload => "Ответ сервера несовместим с клиентским контрактом.",
            ApiReadState.Empty => "Сервер вернул пустой ответ вместо страницы каталога.",
            _ => "Неожиданный ответ от API."
        };
        return summary + (code.HasValue ? $" HTTP {code.Value}." : "") +
            (string.IsNullOrWhiteSpace(error) ? "" : $" {error}") +
            (string.IsNullOrWhiteSpace(correlationId) ? "" : $" Correlation ID: {correlationId}");
    }
}
