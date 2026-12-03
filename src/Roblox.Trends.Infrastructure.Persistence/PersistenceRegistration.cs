using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Dashboard;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Infrastructure.Persistence;

public static class PersistenceRegistration
{
	public static IServiceCollection AddTrendsPersistence(this IServiceCollection services, string connectionString,
        CandidateMonitoringLimits? limits = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        CandidateMonitoringLimits configuredLimits = limits ?? CandidateMonitoringLimits.Default;
        configuredLimits.Validate();
        services.AddSingleton(configuredLimits);
		services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(MonitoringExpectedWorkersPolicy.Empty);
		services.AddDbContext<TrendsDbContext>(options => options.UseNpgsql(connectionString));
		services.AddScoped<ITrendCatalog, PostgresTrendCatalog>();
		services.AddScoped<IReportReader, PostgresReportReader>();
		services.AddScoped<IDashboardHistory, PostgresDashboardHistory>();
		services.AddScoped<IContentClassification, PostgresContentClassification>();
		services.AddScoped<IJobQueue, PostgresJobQueue>();
        services.AddScoped<IMonitoringDiagnosticsReader, PostgresMonitoringDiagnosticsReader>();
        services.AddScoped<IWorkerHeartbeatStore, PostgresWorkerHeartbeatStore>();
        services.AddScoped<ISupervisorChildStore, PostgresSupervisorChildStore>();
        services.AddScoped<IObservationDeadlineStore, PostgresObservationDeadlineStore>();
        services.AddScoped<IMonitoringEventReader, PostgresMonitoringEventReader>();
        services.AddScoped<IMonitoringAlertStore, PostgresMonitoringAlertStore>();
        services.AddScoped<IMonitoringAlertReader, PostgresMonitoringAlertReader>();
        services.AddScoped<IMonitoredGamesReader, PostgresMonitoredGamesReader>();
        services.AddScoped<IGameGrowthCardReader, PostgresGameGrowthCardReader>();
		services.AddScoped<ISchedulerControlStore, PostgresSchedulerControl>();
		services.AddScoped<PostgresChartsMonitoring>();
        services.AddScoped<PostgresCandidateMonitoring>();
        services.AddScoped<ICatalogStatisticsScheduler, PostgresCatalogStatisticsScheduler>();
		services.AddScoped<IUniverseCandidateRegistry, PostgresUniverseCandidateRegistry>();
		services.AddScoped<IUniverseScanScheduler, PostgresUniverseScanScheduler>();
		services.AddScoped<IUniverseScanStore, PostgresUniverseScanStore>();
        services.AddScoped<ICandidateMonitoringScheduler>(provider => provider.GetRequiredService<PostgresCandidateMonitoring>());
        services.AddScoped<ICandidateMonitoringReader>(provider => provider.GetRequiredService<PostgresCandidateMonitoring>());
		services.AddScoped<IGameGrowthReader, PostgresGameGrowthReader>();
		services.AddScoped<ILabelTrendReader, PostgresLabelTrendReader>();
		services.AddScoped<IMechanicThemeCombinationReader, PostgresMechanicThemeCombinationReader>();
		services.AddScoped<IEarlyTrendSignalReader, PostgresEarlyTrendSignalReader>();
        services.AddScoped<ITrendLifecycleStore, PostgresTrendLifecycleStore>();
        services.AddScoped<ITrendOpportunityReader, PostgresTrendOpportunityReader>();
		services.AddScoped<ITrendDiscoveryFeedReader, PostgresTrendDiscoveryFeedReader>();
		services.AddScoped<IChartsMonitoringScheduler>(provider => provider.GetRequiredService<PostgresChartsMonitoring>());
		services.AddScoped<IChartsMonitoringReader>(provider => provider.GetRequiredService<PostgresChartsMonitoring>());
		services.AddScoped<IRobloxDiscoveryRunStore, PostgresRobloxDiscoveryRunStore>();
		services.AddScoped<IDiscoveryCatalog, PostgresDiscoveryCatalog>();
        services.AddScoped<IDiscoveryBootstrapCatalogCounter, PostgresDiscoveryBootstrapCatalogCounter>();
		services.AddScoped<IDiscoveryCatalogOverlapReader, PostgresDiscoveryCatalogOverlapReader>();
		services.AddScoped<IDiscoveryCatalogBrowser, PostgresDiscoveryCatalogBrowser>();
		services.AddScoped<IDiscoveryWorkQueue, PostgresDiscoveryWorkQueue>();
		services.AddScoped<IDiscoveryQuerySeedSource, PostgresDiscoveryQuerySeedSource>();
		services.AddScoped<IDiscoveryRecommendationSeedSource, PostgresDiscoveryRecommendationSeedSource>();
		services.AddScoped<IDiscoveryCreatorSeedSource, PostgresDiscoveryCreatorSeedSource>();
		services.AddScoped<DiscoveryQueryGenerator>();
		services.AddScoped<DiscoverySourcePlanner>();
		services.AddScoped<IJobReader, PostgresJobReader>();
		services.AddScoped<ISnapshotStore, PostgresSnapshotStore>();
		services.AddScoped<IObservationStore, PostgresObservationStore>();
        services.AddScoped<IGameMetadataFreshnessReader, PostgresGameMetadataFreshnessReader>();
		services.AddScoped<IExternalCollectionStore, PostgresExternalCollectionStore>();
		services.AddScoped<IExternalObservationReader, PostgresExternalObservationReader>();
		services.AddScoped<IRetentionCleanup, PostgresRetentionCleanup>();
		return services;
	}

	/// <summary>Adds manual search storage after the host registers its CSV parser.</summary>
	public static IServiceCollection AddTrendsSearchImports(this IServiceCollection services)
	{
		services.AddScoped<IGoogleTrendsImports, PostgresGoogleTrendsImports>();
		return services;
	}
}

