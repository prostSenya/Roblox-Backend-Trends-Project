using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.GoogleDrive;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Sources;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Worker;

var builder = Host.CreateApplicationBuilder(args);
var connection = builder.Configuration.GetConnectionString("Trends")
	?? throw new InvalidOperationException("Configure ConnectionStrings__Trends before starting the worker.");
builder.Services.AddTrendsPersistence(connection);
builder.Services.AddTrendsAnalysis();
builder.Services.AddTrendsGoogleDrive(builder.Configuration);
builder.Services.AddTrendSources(builder.Configuration);
builder.Services.AddScoped<CollectionJobHandler>();
builder.Services.AddScoped<ExternalCollectionJobHandler>();
builder.Services.AddScoped<RobloxDiscoveryJobHandler>();
builder.Services.AddSingleton(WorkerSettings.Read(builder.Configuration));
if (WorkerSettings.Read(builder.Configuration).Role == "lifecycle_once")
{
    builder.Services.AddHostedService<TrendLifecycleOneShotWorker>();
}
else if (WorkerSettings.Read(builder.Configuration).Role == "discovery_once")
{
	builder.Services.AddHostedService<DiscoveryOneShotWorker>();
}
else
{
	builder.Services.AddHostedService<TrendWorker>();
}
await builder.Build().RunAsync();
