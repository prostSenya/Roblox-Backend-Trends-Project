using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Sources;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class SearchImportCompositionTests
{
	[Fact]
	public void SearchImportRegistrationsResolveParserAndStoreWithoutOpeningDatabase()
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddTrendsPersistence("Host=127.0.0.1;Database=unused;Username=unused");
		services.AddTrendsSearchImports();
		services.AddTrendSources(new ConfigurationBuilder().Build());
		using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
		{
			ValidateOnBuild = true, ValidateScopes = true
		});
		using IServiceScope scope = provider.CreateScope();
		Assert.IsType<PostgresGoogleTrendsImports>(scope.ServiceProvider.GetRequiredService<IGoogleTrendsImports>());
	}
}
