using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Search;

namespace Roblox.Trends.Infrastructure.Persistence;

public static class PersistenceRegistration
{
	public static IServiceCollection AddTrendsPersistence(this IServiceCollection services, string connectionString)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
		services.TryAddSingleton(TimeProvider.System);
		services.AddDbContext<TrendsDbContext>(options => options.UseNpgsql(connectionString));
		services.AddScoped<ITrendCatalog, PostgresTrendCatalog>();
		services.AddScoped<IContentClassification, PostgresContentClassification>();
		services.AddScoped<IJobQueue, PostgresJobQueue>();
		services.AddScoped<IRobloxDiscoveryRunStore, PostgresRobloxDiscoveryRunStore>();
		services.AddScoped<IJobReader, PostgresJobReader>();
		services.AddScoped<ISnapshotStore, PostgresSnapshotStore>();
		services.AddScoped<IObservationStore, PostgresObservationStore>();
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

