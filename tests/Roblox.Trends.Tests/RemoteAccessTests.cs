using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Contracts;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class RemoteAccessTests
{
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RemoteReviewActorComesFromCredentialWhileLocalReviewerRemainsExplicit(bool remote)
	{
		var storage = new CapturingClassification();
		using WebApplicationFactory<Program> original = remote ? new RemoteApiFixture() : new DevelopmentApiFactory();
		using WebApplicationFactory<Program> factory = original.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
		{
			services.RemoveAll<IContentClassification>();
			services.AddSingleton<IContentClassification>(storage);
		}));
		using HttpClient client = factory.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
		client.DefaultRequestHeaders.Authorization = new("Bearer", RemoteApiFixture.FirstToken);
		using HttpResponseMessage response = await client.PostAsJsonAsync($"/api/v1/classifications/{Guid.NewGuid()}/review",
			new ClassificationReviewRequestDto("accept", "suggested", "Claimed different reviewer"));
		Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
		Assert.Equal(remote ? "researcher_one" : "Claimed different reviewer", storage.Reviewer);
	}

	[Theory]
	[InlineData("/api/v1/sources")]
	[InlineData("/api/v1/games")]
	[InlineData("/api/v1/reports")]
	[InlineData("/api/v1/monitoring/runtime")]
	[InlineData("/api/v1/capabilities")]
	[InlineData("/api/v1/me")]
	[InlineData("/health/ready")]
	[InlineData("/openapi/v1.json")]
	public async Task RemoteRoutesAndReadinessChallengeAnonymousClients(string path)
	{
		using var factory = new RemoteApiFixture();
		using HttpClient client = factory.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
		using HttpResponseMessage response = await client.GetAsync(path);
		Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
		Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
		Assert.Contains("authentication_required", await response.Content.ReadAsStringAsync());
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TwoNamedResearchersHaveProductReadWriteAndOnlyAdminCanControlScheduler(bool admin)
	{
		using var factory = new RemoteApiFixture(persistence: true);
		using HttpClient client = factory.AuthenticatedClient(admin ? RemoteApiFixture.SecondToken : RemoteApiFixture.FirstToken);
		client.DefaultRequestHeaders.Add("X-Roblox-Trends-Contracts-Version", "1.1.0");
		ApiResearcherDto me = (await client.GetFromJsonAsync<ApiResearcherDto>("/api/v1/me"))!;
		Assert.Equal(admin ? "researcher_two" : "researcher_one", me.Subject);
		Assert.Contains("research.read", me.Permissions);
		Assert.Contains("research.write", me.Permissions);
		BackendCapabilitiesDto capabilities = (await client.GetFromJsonAsync<BackendCapabilitiesDto>("/api/v1/capabilities"))!;
		Assert.Equal(me.Subject, capabilities.Researcher!.Subject);
		Assert.Equal("configured_database", capabilities.ProfileScope);
		Assert.True(capabilities.AuthenticationRequired);
		Assert.Equal("1.1.0", capabilities.ContractsVersion);
		Assert.Equal("1.1.0", capabilities.MinimumConsumerVersion);
		foreach (string feature in new[] { "research.reports", "analysis.jobs", "collection.jobs", "discovery.jobs" })
		{
			Assert.Contains(feature, capabilities.Capabilities);
		}
		Assert.Equal(admin, capabilities.Capabilities.Contains("scheduler.control"));
		using HttpResponseMessage invalidProductWrite = await client.PostAsJsonAsync("/api/v1/classifications/proposals", new { targetKind = "invalid" });
		Assert.Equal(HttpStatusCode.BadRequest, invalidProductWrite.StatusCode);
		using HttpResponseMessage scheduler = await client.PutAsJsonAsync("/api/v1/monitoring/scheduler/control", new SchedulerControlUpdate(false, false, false, false, 7));
		// Admin still needs the pre-existing independent control token.
		Assert.Equal(HttpStatusCode.Forbidden, scheduler.StatusCode);
		Assert.Equal(0, factory.Scheduler.Writes);
		client.DefaultRequestHeaders.Add("X-Roblox-Trends-Control-Token", RemoteApiFixture.ControlToken);
		using HttpResponseMessage authorized = await client.PutAsJsonAsync("/api/v1/monitoring/scheduler/control", new SchedulerControlUpdate(false, false, false, false, 7));
		Assert.Equal(admin ? HttpStatusCode.OK : HttpStatusCode.Forbidden, authorized.StatusCode);
		Assert.Equal(admin ? 1 : 0, factory.Scheduler.Writes);
		if (admin)
		{
			using HttpResponseMessage stale = await client.PutAsJsonAsync("/api/v1/monitoring/scheduler/control", new SchedulerControlUpdate(false, false, false, false, 6));
			Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
		}
	}

	[Fact]
	public async Task ExactExpiryAndRevokedOrUnknownCredentialsCannotReadOrWriteAndDoNotLeakIntoLogs()
	{
		using var factory = new RemoteApiFixture(overrides: new Dictionary<string, string>
		{
			["RemoteAccess:Credentials:0:TokenSha256"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(new string('R', 43))))
		});
		foreach (string token in new[] { RemoteApiFixture.FirstToken, new string('U', 43) })
		{
			using HttpClient client = factory.AuthenticatedClient(token);
			using HttpResponseMessage response = await client.GetAsync("/api/v1/me");
			Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
			Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync());
		}
		factory.Clock.NowUtc = new(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc);
		using HttpClient expired = factory.AuthenticatedClient(RemoteApiFixture.SecondToken);
		using HttpResponseMessage expiredResponse = await expired.PostAsJsonAsync("/api/v1/classifications/proposals", new { });
		Assert.Equal(HttpStatusCode.Unauthorized, expiredResponse.StatusCode);
		Assert.DoesNotContain(factory.Logs, message => message.Contains(RemoteApiFixture.FirstToken, StringComparison.Ordinal)
			|| message.Contains(RemoteApiFixture.SecondToken, StringComparison.Ordinal) || message.Contains(RemoteApiFixture.ControlToken, StringComparison.Ordinal));
	}

	[Theory]
	[InlineData("1.0.0", 409, "client_contract_incompatible")]
	[InlineData("2.0.0", 409, "client_contract_incompatible")]
	[InlineData("broken", 400, "client_contract_version_invalid")]
	[InlineData("1.1.0.0", 400, "client_contract_version_invalid")]
	[InlineData("1. 1.0", 400, "client_contract_version_invalid")]
	public async Task NegotiatedContractsRejectUnsupportedOrMalformedVersions(string version, int status, string code)
	{
		using var factory = new RemoteApiFixture();
		using HttpClient client = factory.AuthenticatedClient();
		client.DefaultRequestHeaders.TryAddWithoutValidation("X-Roblox-Trends-Contracts-Version", version);
		using HttpResponseMessage response = await client.GetAsync("/api/v1/capabilities");
		Assert.Equal(status, (int)response.StatusCode);
		Assert.Contains(code, await response.Content.ReadAsStringAsync());
	}

	[Theory]
	[InlineData("Basic synthetic")]
	[InlineData("Bearer short")]
	[InlineData("Bearer AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA!")]
	public async Task MalformedAuthorizationNeverReachesProtectedRoutes(string authorization)
	{
		using var factory = new RemoteApiFixture();
		using HttpClient client = factory.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
		client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);
		using HttpResponseMessage response = await client.GetAsync("/api/v1/me");
		Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
	}

	[Fact]
	public async Task PlaintextAndSpoofedForwardedHeadersNeverAuthenticateOrRedirectButMinimalLivenessRemainsAvailable()
	{
		using var factory = new RemoteApiFixture();
		using HttpClient client = factory.AuthenticatedClient(origin: "http://localhost");
		client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
		using HttpResponseMessage response = await client.GetAsync("/api/v1/me");
		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Null(response.Headers.Location);
		Assert.Contains("https_required", await response.Content.ReadAsStringAsync());
		client.DefaultRequestHeaders.Authorization = null;
		using HttpResponseMessage live = await client.GetAsync("/health/live");
		Assert.Equal(HttpStatusCode.OK, live.StatusCode);
		Assert.Equal("{\"status\":\"healthy\"}", await live.Content.ReadAsStringAsync());
	}

	[Theory]
	[InlineData("RemoteAccess:AuthEnabled", "false")]
	[InlineData("RemoteAccess:AuthEnabled", "broken")]
	[InlineData("RobloxTrends:LocalDesktop", "true")]
	[InlineData("RemoteAccess:Credentials:0:TokenSha256", "raw-secret-is-not-a-hash")]
	[InlineData("RemoteAccess:Credentials:0:ExpiresAtUtc", "2026-11-21T00:00:00")]
	[InlineData("RemoteAccess:Credentials:0:Permissions:0", "unknown.permission")]
	[InlineData("RemoteAccess:Credentials:1:Subject", "researcher_one")]
	public void InvalidOrAmbiguousRemoteConfigurationFailsBeforeServingRequests(string key, string value)
	{
		using var factory = new RemoteApiFixture(overrides: new Dictionary<string, string> { [key] = value });
		InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
		Assert.DoesNotContain(RemoteApiFixture.FirstToken, error.ToString());
		Assert.DoesNotContain("raw-secret-is-not-a-hash", error.Message);
	}

	[Fact]
	public async Task ActualKestrelHttpsAcceptsBothResearchersUsingOnlyFixtureCertificateTrust()
	{
		using RSA key = RSA.Create(2048);
		var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
		var names = new SubjectAlternativeNameBuilder();
		names.AddDnsName("localhost");
		names.AddIpAddress(IPAddress.Loopback);
		request.CertificateExtensions.Add(names.Build());
		request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
		using X509Certificate2 generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
		// Schannel needs a named key container; default PFX import deletes its temporary key when disposed.
		// No certificate is installed in the Windows trust store or exported to a fixture file.
		using X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), null);
		using var factory = new RemoteApiFixture();
		factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
		factory.StartServer();
		string address = Assert.Single(factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses);
		using var transport = new SocketsHttpHandler { AllowAutoRedirect = false };
		var chain = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
		chain.CustomTrustStore.Add(certificate);
		transport.SslOptions.CertificateChainPolicy = chain;
		using var client = new HttpClient(transport) { BaseAddress = new(address) };
		foreach (string token in new[] { RemoteApiFixture.FirstToken, RemoteApiFixture.SecondToken })
		{
			client.DefaultRequestHeaders.Authorization = new("Bearer", token);
			using HttpResponseMessage response = await client.GetAsync("/api/v1/me");
			Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		}
		using var untrusted = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
		await Assert.ThrowsAsync<HttpRequestException>(() => untrusted.GetAsync(new Uri(new Uri(address), "/health/live")));
	}

	private sealed class CapturingClassification : IContentClassification
	{
		public string? Reviewer { get; private set; }
		public Task<BackendResult<ClassificationSuggestionDto>> ReviewAsync(Guid id, ClassificationReviewRequestDto request, CancellationToken cancellationToken)
		{
			Reviewer = request.Reviewer;
			return Task.FromResult(BackendResult<ClassificationSuggestionDto>.NotFound());
		}
		public Task<BackendResult<ClassificationBatchDto>> GenerateAsync(ClassificationGenerateRequestDto request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<BackendResult<ClassificationSuggestionDto>> ProposeAsync(ClassificationProposalRequestDto request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<BackendResult<PagedResult<ClassificationSuggestionDto>>> ListAsync(ClassificationSuggestionQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<BackendResult<PagedResult<ExternalContentDto>>> ReadContentAsync(PageQuery pagination, string? sourceId, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
