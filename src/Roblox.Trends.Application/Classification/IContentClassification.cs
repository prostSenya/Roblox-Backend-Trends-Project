using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Classification;

public interface IContentClassification
{
	Task<BackendResult<ClassificationBatchDto>> GenerateAsync(ClassificationGenerateRequestDto request, CancellationToken cancellationToken);
	Task<BackendResult<ClassificationSuggestionDto>> ProposeAsync(ClassificationProposalRequestDto request, CancellationToken cancellationToken);
	Task<BackendResult<ClassificationSuggestionDto>> ReviewAsync(Guid id, ClassificationReviewRequestDto request, CancellationToken cancellationToken);
	Task<BackendResult<PagedResult<ClassificationSuggestionDto>>> ListAsync(ClassificationSuggestionQuery query, CancellationToken cancellationToken);
	Task<BackendResult<PagedResult<ExternalContentDto>>> ReadContentAsync(PageQuery pagination, string? sourceId, CancellationToken cancellationToken);
}
