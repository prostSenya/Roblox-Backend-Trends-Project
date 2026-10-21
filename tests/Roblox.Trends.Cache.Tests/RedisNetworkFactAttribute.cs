using Xunit;

namespace Roblox.Trends.Cache.Tests;

public sealed class RedisNetworkFactAttribute : FactAttribute
{
	public RedisNetworkFactAttribute()
	{
		if (Environment.GetEnvironmentVariable("ROBLOX_TRENDS_REDIS_NETWORK_ACCEPTANCE") != "1")
		{
			Skip = "Opt-in real TCP/owned PostgreSQL acceptance; set ROBLOX_TRENDS_REDIS_NETWORK_ACCEPTANCE=1 and explicit owned fixture paths/connection.";
		}
		Timeout = 180_000;
	}
}
