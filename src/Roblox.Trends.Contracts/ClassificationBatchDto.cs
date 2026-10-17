namespace Roblox.Trends.Contracts;

public sealed record ClassificationBatchDto(IReadOnlyList<ClassificationSuggestionDto> Items, IReadOnlyList<string> Diagnostics);
