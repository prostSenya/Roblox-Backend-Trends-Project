using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class TrendsDbContextFactory : IDesignTimeDbContextFactory<TrendsDbContext>
{
	public TrendsDbContext CreateDbContext(string[] args)
	{
		var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Trends")
			?? "Host=127.0.0.1;Database=roblox_trends_design;Username=postgres";
		return new TrendsDbContext(new DbContextOptionsBuilder<TrendsDbContext>().UseNpgsql(connection).Options, TimeProvider.System);
	}
}
