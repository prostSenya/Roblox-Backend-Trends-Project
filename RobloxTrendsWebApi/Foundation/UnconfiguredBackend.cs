using Roblox.Trends.Application;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Application.Exports;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;

namespace Roblox.Trends.Api.Foundation;

/// <summary>Rejects requests until persistent implementations are registered.</summary>
internal sealed class UnconfiguredBackend(IGoogleTrendsCsvParser parser) : ITrendCatalog, IAnalysisJobs, IReportReader, IExportJobs, ICollectionJobs, IExternalCollectionJobs, IExternalObservationReader, IContentClassification, IGoogleTrendsImports, IRobloxDiscoveryJobs
{
	public Task<BackendResult<PagedResult<GameListItemDto>>> GetGamesAsync(GameQuery query, CancellationToken cancellationToken) =>
		UnavailableAsync<PagedResult<GameListItemDto>>(cancellationToken);

	public Task<BackendResult<GameDetailsDto>> GetGameAsync(UniverseId universeId, CancellationToken cancellationToken) =>
		UnavailableAsync<GameDetailsDto>(cancellationToken);

	public Task<BackendResult<PagedResult<MechanicRowDto>>> GetMechanicsAsync(PageQuery query, CancellationToken cancellationToken) =>
		UnavailableAsync<PagedResult<MechanicRowDto>>(cancellationToken);

	public Task<BackendResult<PagedResult<ThemeRowDto>>> GetThemesAsync(PageQuery query, CancellationToken cancellationToken) =>
		UnavailableAsync<PagedResult<ThemeRowDto>>(cancellationToken);

	public Task<BackendResult<JobAcceptedDto>> CreateAsync(AnalysisJobRequestDto request, CancellationToken cancellationToken) =>
		UnavailableAsync<JobAcceptedDto>(cancellationToken);

	public Task<BackendResult<AnalysisJobStatusDto>> GetStatusAsync(Guid jobId, CancellationToken cancellationToken) =>
		UnavailableAsync<AnalysisJobStatusDto>(cancellationToken);

	public Task<BackendResult<AnalysisSnapshotDto>> GetSnapshotAsync(Guid snapshotId, CancellationToken cancellationToken) =>
		UnavailableAsync<AnalysisSnapshotDto>(cancellationToken);

	public Task<BackendResult<ReportPageDto>> ReadAsync(ReportListQuery query, CancellationToken cancellationToken) =>
		UnavailableAsync<ReportPageDto>(cancellationToken);

	public Task<BackendResult<ExportJobAcceptedDto>> CreateGoogleDriveAsync(Guid reportId, string format, CancellationToken cancellationToken) =>
		UnavailableAsync<ExportJobAcceptedDto>(cancellationToken);

	Task<BackendResult<ExportJobStatusDto>> IExportJobs.GetStatusAsync(Guid jobId, CancellationToken cancellationToken) =>
		UnavailableAsync<ExportJobStatusDto>(cancellationToken);

	public Task<BackendResult<JobAcceptedDto>> CreateRobloxAsync(long universeId, CancellationToken cancellationToken) =>
		UnavailableAsync<JobAcceptedDto>(cancellationToken);

	Task<BackendResult<CollectionJobStatusDto>> ICollectionJobs.GetStatusAsync(Guid jobId, CancellationToken cancellationToken) =>
		UnavailableAsync<CollectionJobStatusDto>(cancellationToken);

	public Task<BackendResult<JobAcceptedDto>> CreateAsync(string sourceId, ExternalCollectionRequestDto request, CancellationToken cancellationToken) =>
		UnavailableAsync<JobAcceptedDto>(cancellationToken);

	Task<BackendResult<CollectionJobStatusDto>> IExternalCollectionJobs.GetStatusAsync(Guid jobId, CancellationToken cancellationToken) =>
		UnavailableAsync<CollectionJobStatusDto>(cancellationToken);

	public Task<BackendResult<PagedResult<ExternalObservationListItemDto>>> ReadAsync(
		string sourceId, PageQuery pagination, string? externalEntityId, CancellationToken cancellationToken) =>
		UnavailableAsync<PagedResult<ExternalObservationListItemDto>>(cancellationToken);

	public Task<BackendResult<ClassificationBatchDto>> GenerateAsync(ClassificationGenerateRequestDto request, CancellationToken cancellationToken) =>
		UnavailableAsync<ClassificationBatchDto>(cancellationToken);

	public Task<BackendResult<ClassificationSuggestionDto>> ProposeAsync(ClassificationProposalRequestDto request, CancellationToken cancellationToken) =>
		UnavailableAsync<ClassificationSuggestionDto>(cancellationToken);

	public Task<BackendResult<ClassificationSuggestionDto>> ReviewAsync(Guid id, ClassificationReviewRequestDto request, CancellationToken cancellationToken) =>
		UnavailableAsync<ClassificationSuggestionDto>(cancellationToken);

	public Task<BackendResult<PagedResult<ClassificationSuggestionDto>>> ListAsync(ClassificationSuggestionQuery query, CancellationToken cancellationToken) =>
		UnavailableAsync<PagedResult<ClassificationSuggestionDto>>(cancellationToken);

	public Task<BackendResult<PagedResult<ExternalContentDto>>> ReadContentAsync(PageQuery pagination, string? sourceId, CancellationToken cancellationToken) =>
		UnavailableAsync<PagedResult<ExternalContentDto>>(cancellationToken);

	Task<BackendResult<JobAcceptedDto>> IRobloxDiscoveryJobs.CreateAsync(CancellationToken cancellationToken) =>
		UnavailableAsync<JobAcceptedDto>(cancellationToken);

	Task<BackendResult<JobAcceptedDto>> IRobloxDiscoveryJobs.CreateGenreAsync(CancellationToken cancellationToken) =>
		UnavailableAsync<JobAcceptedDto>(cancellationToken);

	Task<BackendResult<RobloxDiscoveryJobStatusDto>> IRobloxDiscoveryJobs.GetStatusAsync(Guid jobId, CancellationToken cancellationToken) =>
		UnavailableAsync<RobloxDiscoveryJobStatusDto>(cancellationToken);

	public Task<BackendResult<RobloxDiscoveryRunDto>> GetRunAsync(Guid runId, CancellationToken cancellationToken) =>
		UnavailableAsync<RobloxDiscoveryRunDto>(cancellationToken);

	public Task<BackendResult<PagedResult<RobloxDiscoveryRunSummaryDto>>> ListRunsAsync(PageQuery query, CancellationToken cancellationToken) =>
		UnavailableAsync<PagedResult<RobloxDiscoveryRunSummaryDto>>(cancellationToken);

	private static Task<BackendResult<T>> UnavailableAsync<T>(CancellationToken cancellationToken) where T : class
	{
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(BackendResult<T>.Unavailable("persistence_not_configured"));
	}

	public Task<BackendResult<GoogleTrendsImportResultDto>> ImportAsync(GoogleTrendsImportRequestDto request, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		BackendResult<ParsedGoogleTrendsImport> parsed = parser.Parse(request, TimeProvider.System.GetUtcNow().UtcDateTime);
		return parsed.Kind == BackendResultKind.Success
			? UnavailableAsync<GoogleTrendsImportResultDto>(cancellationToken)
			: Task.FromResult(BackendResult<GoogleTrendsImportResultDto>.Invalid(parsed.ErrorCode ?? "invalid_google_trends_import"));
	}

	public Task<BackendResult<GoogleTrendsImportDto>> GetAsync(Guid id, CancellationToken cancellationToken) =>
		UnavailableAsync<GoogleTrendsImportDto>(cancellationToken);

	public Task<BackendResult<PagedResult<GoogleTrendsImportSummaryDto>>> ListAsync(PageQuery query, CancellationToken cancellationToken) =>
		UnavailableAsync<PagedResult<GoogleTrendsImportSummaryDto>>(cancellationToken);
}
