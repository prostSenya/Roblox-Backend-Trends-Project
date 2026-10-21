namespace Roblox.Trends.Contracts;

/// <summary>Server-owned compatibility and enabled features for the authenticated profile.</summary>
public sealed record BackendCapabilitiesDto(string ApiVersion, string ContractsVersion, string MinimumConsumerVersion,
	int SupportedContractsMajor, string ProfileScope, bool AuthenticationRequired, ApiResearcherDto? Researcher,
	IReadOnlyList<string> Capabilities);
