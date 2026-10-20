using System.Net;
using System.Text;
using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>
/// One reviewed GET page, no retries, with shared HTTP budget provided by DI.
/// The caller owns persistence, plan limits and explicit run activation.
/// </summary>
public sealed class RobloxDiscoveryLivePageClient(HttpClient httpClient,
	RobloxDiscoveryPageAdapter adapter, TimeProvider clock)
{
	private const int MaximumBodyBytes = 1024 * 1024;

	public async Task<DiscoveryPageResult> FetchAsync(DiscoveryWorkRequest work,
		CancellationToken cancellationToken)
	{
		Uri uri = adapter.BuildRequestUri(work);
		if (uri.Scheme != Uri.UriSchemeHttps || uri.Host is not ("apis.roblox.com" or "games.roblox.com"))
		{
			throw new DiscoverySourceContractException("Unexpected source URL.");
		}
		using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20), clock);
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
		using var request = new HttpRequestMessage(HttpMethod.Get, uri);
		using HttpResponseMessage response = await httpClient.SendAsync(request,
			HttpCompletionOption.ResponseHeadersRead, linked.Token);
		if (response.StatusCode == HttpStatusCode.TooManyRequests)
		{
			throw new RobloxSharedBudgetDeferredException("roblox_discovery_429");
		}
		if (!response.IsSuccessStatusCode)
		{
			throw new DiscoveryLiveHttpException((int)response.StatusCode);
		}
		if (response.Content.Headers.ContentLength > MaximumBodyBytes)
		{
			throw new DiscoverySourceContractException("Provider response exceeds the allowed size.");
		}
		await using Stream stream = await response.Content.ReadAsStreamAsync(linked.Token);
		using var buffer = new MemoryStream();
		byte[] chunk = new byte[16 * 1024];
		int read;
		while ((read = await stream.ReadAsync(chunk, linked.Token)) != 0)
		{
			if (buffer.Length + read > MaximumBodyBytes)
			{
				throw new DiscoverySourceContractException("Provider response exceeds the allowed size.");
			}
			buffer.Write(chunk, 0, read);
		}
		// No raw provider payload, session token or opaque cursor is persisted by the client.
		return adapter.Parse(work, Encoding.UTF8.GetString(buffer.ToArray()), clock.GetUtcNow().UtcDateTime);
	}
}

public sealed class DiscoveryLiveHttpException(int statusCode) : Exception("Roblox discovery HTTP error.")
{
	public int StatusCode { get; } = statusCode;
}
