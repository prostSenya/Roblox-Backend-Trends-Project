using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application.Exports;

namespace Roblox.Trends.Infrastructure.GoogleDrive;

public static class GoogleDriveRegistration
{
	public static IServiceCollection AddTrendsGoogleDrive(this IServiceCollection services, IConfiguration configuration)
	{
		services.AddOptions<GoogleDriveOptions>().Bind(configuration.GetSection("GoogleDrive"))
			.Validate(options => options.AccessToken is null || options.AccessToken.Length <= 8192 && options.AccessToken.Any(char.IsControl) == false,
				"Google Drive access token must be a bounded token without control characters.")
			.Validate(options => string.IsNullOrWhiteSpace(options.FolderId) || GoogleDriveClient.IsValidFileId(options.FolderId),
				"Google Drive folder ID must be a valid file identifier.")
			.ValidateOnStart();
		services.TryAddSingleton(TimeProvider.System);
		services.AddHttpClient<GoogleDriveClient>(client => client.Timeout = TimeSpan.FromSeconds(60))
			.RedactLoggedHeaders(["Authorization"])
			.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
		services.AddScoped<IExportJobs, PostgresExportJobs>();
		services.AddScoped<IExportCompletionStore, PostgresExportCompletionStore>();
		services.AddScoped<GoogleDriveExportHandler>();
		return services;
	}
}
