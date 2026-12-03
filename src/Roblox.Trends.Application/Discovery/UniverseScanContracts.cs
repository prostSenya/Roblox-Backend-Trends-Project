using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Discovery;

public sealed record UniverseScanBatch(SourceAvailability Availability,
	IReadOnlyList<SourceEntity> Entities, IReadOnlyList<ObservationDto> Observations,
	string? ReasonCode = null, DateTime? RetryNotBeforeUtc = null);

/// <summary>One games API request provides both metadata and real current measurements.</summary>
public interface IUniverseScanSource
{
	Task<UniverseScanBatch> ReadAsync(IReadOnlyList<long> universeIds, CancellationToken cancellationToken);
}

public interface IUniverseScanStore
{
	Task<bool> CommitAsync(JobLease lease, UniverseScanJobPayload request,
		UniverseScanBatch batch, CancellationToken cancellationToken);
}

public interface IUniverseScanScheduler
{
	Task<UniverseScanScheduleOutcome> RunOnceAsync(UniverseScanOptions options, CancellationToken cancellationToken);
}

public sealed record UniverseScanScheduleOutcome(bool Scheduled, string Reason, Guid? JobId = null);
