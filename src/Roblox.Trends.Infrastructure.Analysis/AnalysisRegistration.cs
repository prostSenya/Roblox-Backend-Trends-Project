using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application.Analysis;

namespace Roblox.Trends.Infrastructure.Analysis;

public static class AnalysisRegistration
{
	public static IServiceCollection AddTrendsAnalysis(this IServiceCollection services)
	{
		services.TryAddSingleton(TimeProvider.System);
		services.AddScoped<IAnalysisJobs, PostgresAnalysisJobs>();
		services.AddScoped<IAnalysisInputReader, PostgresAnalysisInputReader>();
		services.AddScoped<AnalysisJobHandler>();
		return services;
	}
}
