using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresExternalObservationReader(TrendsDbContext db) : IExternalObservationReader
{
	public async Task<BackendResult<PagedResult<ExternalObservationListItemDto>>> ReadAsync(string sourceId, PageQuery pagination,
		string? externalEntityId, CancellationToken cancellationToken)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
		ArgumentNullException.ThrowIfNull(pagination);
		if (sourceId.Length > 64 || externalEntityId?.Length > 256 || pagination.IsValid == false)
		{
			throw new ArgumentOutOfRangeException(nameof(pagination), "Source, entity and pagination bounds must be valid.");
		}
		var observations = db.ExternalObservations.AsNoTracking().Where(row => row.SourceId == sourceId);
		if (string.IsNullOrWhiteSpace(externalEntityId) == false)
		{
			observations = observations.Where(row => row.ExternalEntityId == externalEntityId);
		}
		long total = await observations.LongCountAsync(cancellationToken);
		var page = observations.OrderByDescending(row => row.ObservedAtUtc).ThenBy(row => row.Id)
			.Skip((pagination.Page - 1) * pagination.PageSize).Take(pagination.PageSize);
		ExternalObservationListItemDto[] items = await (from observation in page
			join entity in db.ExternalEntities.AsNoTracking() on observation.EntityId equals entity.Id into metadata
			from entity in metadata.DefaultIfEmpty()
			orderby observation.ObservedAtUtc descending, observation.Id
			select new ExternalObservationListItemDto(new ObservationDto(observation.SourceId, observation.ExternalEntityId,
				observation.EntityKind, observation.MetricKey, observation.Value, observation.UnitScale, observation.WindowStartUtc,
				observation.WindowEndUtc, observation.ObservedAtUtc, observation.CollectedAtUtc, observation.Region, observation.Language,
				observation.DataQuality, observation.Provenance, observation.AdapterVersion), entity == null ? string.Empty : entity.Title,
				entity == null ? null : entity.Url)).ToArrayAsync(cancellationToken);
		return BackendResult<PagedResult<ExternalObservationListItemDto>>.Success(new PagedResult<ExternalObservationListItemDto>(
			items, pagination.Page, pagination.PageSize, total));
	}
}
