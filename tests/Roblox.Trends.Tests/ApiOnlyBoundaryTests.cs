using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class ApiOnlyBoundaryTests
{
	[Theory]
	[InlineData("Development", false)]
	[InlineData("Production", true)]
	[InlineData("Production", false)]
	public async Task BackendNeverServesProductScreensOrBrowserModulesAsync(string environment, bool localDesktop)
	{
		using WebApplicationFactory<Program> factory = CreateFactory(environment, localDesktop);
		using HttpClient client = CreateClient(factory);
		foreach (string path in new[] { "/app/index.html", "/app/main.mjs", "/app/data.mjs", "/app/styles.css", "/discovery-lab/index.html" })
		{
			using HttpResponseMessage response = await client.GetAsync(path);
			Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
		}
	}

	[Theory]
	[InlineData("Development", false)]
	[InlineData("Production", true)]
	[InlineData("Production", false)]
	public async Task HealthAndVersionedRestRemainAvailableWithoutProductUiAsync(string environment, bool localDesktop)
	{
		using WebApplicationFactory<Program> factory = CreateFactory(environment, localDesktop);
		using HttpClient client = CreateClient(factory);
		using HttpResponseMessage live = await client.GetAsync("/health/live");
		using HttpResponseMessage ready = await client.GetAsync("/health/ready");
		using HttpResponseMessage sources = await client.GetAsync("/api/v1/sources");
		using HttpResponseMessage runtime = await client.GetAsync("/api/v1/monitoring/runtime");

		Assert.Equal(HttpStatusCode.OK, live.StatusCode);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
		Assert.Equal(HttpStatusCode.OK, sources.StatusCode);
		Assert.Equal(HttpStatusCode.ServiceUnavailable, runtime.StatusCode);
	}

	private static WebApplicationFactory<Program> CreateFactory(string environment, bool localDesktop)
	{
		if (localDesktop == false)
		{
			return new RemoteApiFixture().WithWebHostBuilder(builder => builder.UseEnvironment(environment));
		}
		return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
		{
			builder.UseEnvironment(environment);
			builder.UseSetting("RobloxTrends:LocalDesktop", localDesktop.ToString());
			builder.UseSetting("RemoteAccess:AuthEnabled", "false");
			builder.UseSetting("ConnectionStrings:Trends", string.Empty);
			builder.UseSetting("ConnectionStrings:Redis", string.Empty);
		});
	}

	private static HttpClient CreateClient(WebApplicationFactory<Program> factory)
	{
		HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
		{
			BaseAddress = new Uri("https://localhost"),
			AllowAutoRedirect = false
		});
		client.DefaultRequestHeaders.Authorization = new("Bearer", RemoteApiFixture.FirstToken);
		return client;
	}
}
