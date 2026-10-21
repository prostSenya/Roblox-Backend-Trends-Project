namespace Roblox.Trends.Contracts;

/// <summary>Identity and permissions of the current API credential, never the credential or its hash.</summary>
public sealed record ApiResearcherDto(string Subject, string DisplayName, IReadOnlyList<string> Permissions,
	DateTime CredentialExpiresAtUtc);
