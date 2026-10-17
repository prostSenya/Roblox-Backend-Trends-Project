using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresSnapshotStore(TrendsDbContext db) : ISnapshotStore
{
	public async Task<AnalysisSnapshotDto?> ReadAsync(Guid snapshotId, CancellationToken cancellationToken)
	{
		var snapshot = await db.AnalysisSnapshots.AsNoTracking().SingleOrDefaultAsync(row => row.SnapshotId == snapshotId, cancellationToken);
		return snapshot is null ? null : JsonSerializer.Deserialize<AnalysisSnapshotDto>(snapshot.GamesJson);
	}

	public async Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, AnalysisSnapshotDto snapshot, DateTime inputsExpireAtUtc, string inputsJson, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(snapshot);
		ArgumentException.ThrowIfNullOrWhiteSpace(snapshot.AlgorithmVersion);
		if (snapshot.Games.Count > 500 || inputsJson.Length > 33554432 || inputsExpireAtUtc.Kind != DateTimeKind.Utc
			|| snapshot.CreatedAtUtc.Kind != DateTimeKind.Utc || snapshot.PeriodStartUtc.Kind != DateTimeKind.Utc
			|| snapshot.PeriodEndUtc.Kind != DateTimeKind.Utc || snapshot.PeriodStartUtc > snapshot.PeriodEndUtc)
		{
			throw new ArgumentException("Snapshot bounds and UTC timestamps must be valid.", nameof(snapshot));
		}
		using var inputs = JsonDocument.Parse(inputsJson);
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		if (await JobFence.LockAsync(db, jobId, leaseToken, cancellationToken) == false)
		{
			return false;
		}
		var now = db.RetentionNowUtc;
		if (inputsExpireAtUtc <= now)
		{
			return false;
		}
		var expiry = new[] { now.AddDays(45), inputsExpireAtUtc }.Min();
		db.AnalysisSnapshots.Add(new AnalysisSnapshotRow
		{
			SnapshotId = snapshot.SnapshotId, AlgorithmVersion = snapshot.AlgorithmVersion, CreatedAtUtc = snapshot.CreatedAtUtc,
			PeriodStartUtc = snapshot.PeriodStartUtc, PeriodEndUtc = snapshot.PeriodEndUtc,
			GamesJson = JsonSerializer.Serialize(snapshot), InputsJson = inputsJson, PersistedAtUtc = now, ExpiresAtUtc = expiry
		});
		foreach (var game in snapshot.Games)
		{
			db.SnapshotRows.Add(new SnapshotResultRow
			{
				Id = Guid.NewGuid(), SnapshotId = snapshot.SnapshotId, EntityKind = "game", EntityId = game.UniverseId.ToString(CultureInfo.InvariantCulture),
				PopularityScore = game.PopularityScore, GrowthScore = game.GrowthScore, OpportunityScore = game.OpportunityScore,
				Phase = game.Phase, Confidence = game.Confidence, PersistedAtUtc = now, ExpiresAtUtc = expiry
			});
		}
		await db.SaveChangesAsync(cancellationToken);
		if (await new PostgresJobQueue(db).CompleteAsync(jobId, leaseToken, snapshot.SnapshotId, cancellationToken) == false)
		{
			return false;
		}
		await transaction.CommitAsync(cancellationToken);
		return true;
	}
}
