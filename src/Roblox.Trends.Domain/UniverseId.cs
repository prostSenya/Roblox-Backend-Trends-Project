using System.Globalization;

namespace Roblox.Trends.Domain;

public readonly record struct UniverseId
{
	public UniverseId(long value)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
		Value = value;
	}

	public long Value { get; }

	public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
