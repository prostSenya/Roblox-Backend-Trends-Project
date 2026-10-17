namespace Roblox.Trends.Domain;

public readonly record struct ObservationWindow
{
	public ObservationWindow(DateTime startUtc, DateTime endUtc)
	{
		if (startUtc.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("The observation window start must use UTC.", nameof(startUtc));
		}

		if (endUtc.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("The observation window end must use UTC.", nameof(endUtc));
		}

		if (startUtc > endUtc)
		{
			throw new ArgumentException("The observation window end must not precede its start.", nameof(endUtc));
		}

		StartUtc = startUtc;
		EndUtc = endUtc;
	}

	public DateTime StartUtc { get; }

	public DateTime EndUtc { get; }
}
