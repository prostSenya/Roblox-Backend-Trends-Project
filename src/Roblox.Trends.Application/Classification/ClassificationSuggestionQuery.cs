using Roblox.Trends.Application.Catalog;

namespace Roblox.Trends.Application.Classification;

public sealed record ClassificationSuggestionQuery(PageQuery Pagination, string? Status = null, string? TargetKind = null, string? TargetId = null);
