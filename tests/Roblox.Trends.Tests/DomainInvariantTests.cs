using System.Globalization;
using Roblox.Trends.Domain;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class DomainInvariantTests
{
	[Theory]
	[InlineData(0L)]
	[InlineData(-1L)]
	[InlineData(long.MinValue)]
	public void UniverseIdRejectsNonPositiveValues(long value)
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => new UniverseId(value));
	}

	[Theory]
	[InlineData(1L)]
	[InlineData(long.MaxValue)]
	public void UniverseIdPreservesPositiveValues(long value)
	{
		var universeId = new UniverseId(value);

		Assert.Equal(value, universeId.Value);
		Assert.Equal(value.ToString(CultureInfo.InvariantCulture), universeId.ToString());
	}

	[Theory]
	[InlineData(DateTimeKind.Local, DateTimeKind.Utc)]
	[InlineData(DateTimeKind.Unspecified, DateTimeKind.Utc)]
	[InlineData(DateTimeKind.Utc, DateTimeKind.Local)]
	[InlineData(DateTimeKind.Utc, DateTimeKind.Unspecified)]
	public void ObservationWindowRejectsNonUtcBoundaries(DateTimeKind startKind, DateTimeKind endKind)
	{
		var start = new DateTime(2026, 10, 15, 12, 0, 0, startKind);
		var end = new DateTime(2026, 10, 15, 13, 0, 0, endKind);

		Assert.Throws<ArgumentException>(() => new ObservationWindow(start, end));
	}

	[Fact]
	public void ObservationWindowRejectsReversedBoundaries()
	{
		var endUtc = new DateTime(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc);

		Assert.Throws<ArgumentException>(() => new ObservationWindow(endUtc.AddTicks(1), endUtc));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(3600)]
	public void ObservationWindowAcceptsOrderedUtcBoundaries(int durationSeconds)
	{
		var startUtc = new DateTime(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc);
		DateTime endUtc = startUtc.AddSeconds(durationSeconds);

		var window = new ObservationWindow(startUtc, endUtc);

		Assert.Equal(startUtc, window.StartUtc);
		Assert.Equal(endUtc, window.EndUtc);
	}
}
