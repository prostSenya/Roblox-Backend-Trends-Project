namespace Roblox.Trends.Application.Monitoring;

/// <summary>Finite observation campaigns for games found by the sequential Universe ID scan.</summary>
public interface IUniverseCandidateRegistry
{
	Task RegisterAsync(IReadOnlyList<long> universeIds, CancellationToken cancellationToken);
	Task<UniverseCandidateEvaluationOutcome> RunOnceAsync(CancellationToken cancellationToken);
}

public sealed record UniverseCandidateEvaluationOutcome(int Evaluated, int Promoted, int Excluded, bool LockAcquired);
