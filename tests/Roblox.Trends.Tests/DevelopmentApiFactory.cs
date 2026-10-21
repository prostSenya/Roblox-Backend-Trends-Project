using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Roblox.Trends.Tests;

public sealed class DevelopmentApiFactory : WebApplicationFactory<Program>
{
	protected override void ConfigureWebHost(IWebHostBuilder builder)
	{
		builder.UseEnvironment("Development");
		builder.UseSetting("RobloxTrends:LocalDesktop", "true");
		builder.UseSetting("RemoteAccess:AuthEnabled", "false");
		builder.UseSetting("ConnectionStrings:Trends", string.Empty);
		builder.UseSetting("ConnectionStrings:Redis", string.Empty);
	}
}
