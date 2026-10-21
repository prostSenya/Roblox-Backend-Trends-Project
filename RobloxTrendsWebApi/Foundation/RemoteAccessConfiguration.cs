namespace Roblox.Trends.Api.Foundation;

internal static class RemoteAccessConfiguration
{
	public static RemoteAccessProfile Read(IConfiguration configuration, bool localDesktop)
	{
		string? enabledValue = configuration["RemoteAccess:AuthEnabled"];
		if (enabledValue is not null && bool.TryParse(enabledValue, out _) == false)
		{
			throw new InvalidOperationException("RemoteAccess:AuthEnabled must be a boolean.");
		}
		bool enabled = bool.TryParse(enabledValue, out bool parsed) && parsed;
		if (localDesktop == enabled)
		{
			throw new InvalidOperationException("Choose exactly one API profile: LocalDesktop or configured RemoteAccess:AuthEnabled.");
		}
		if (enabled == false)
		{
			return new(false, []);
		}
		IConfigurationSection[] sections = configuration.GetSection("RemoteAccess:Credentials").GetChildren().ToArray();
		if (sections.Length is < 1 or > 16)
		{
			throw new InvalidOperationException("RemoteAccess requires between 1 and 16 configured token hashes.");
		}
		var credentials = new List<ResearcherCredential>(sections.Length);
		var subjects = new HashSet<string>(StringComparer.Ordinal);
		var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (IConfigurationSection section in sections)
		{
			string? subject = section["Subject"];
			string? name = section["DisplayName"];
			string? hash = section["TokenSha256"];
			string? expiry = section["ExpiresAtUtc"];
			string[] permissions = section.GetSection("Permissions").GetChildren().Select(item => item.Value ?? string.Empty).ToArray();
			if (subject is null || name is null || hash is null)
			{
				throw InvalidCredential();
			}
			bool invalidIdentity = subject.Length is < 1 or > 64
				|| subject.Any(character => char.IsAsciiLetterOrDigit(character) == false && character is not ('-' or '_'))
				|| string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl);
			bool invalidHash = hash.Length != 64 || hash.Any(character => char.IsAsciiHexDigit(character) == false);
			bool invalidExpiry = DateTime.TryParse(expiry, System.Globalization.CultureInfo.InvariantCulture,
				System.Globalization.DateTimeStyles.RoundtripKind, out DateTime expiresAtUtc) == false
				|| expiresAtUtc.Kind != DateTimeKind.Utc || expiresAtUtc == DateTime.MinValue;
			bool invalidPermissions = permissions.Length is < 2 or > 3 || permissions.Distinct(StringComparer.Ordinal).Count() != permissions.Length
				|| permissions.Contains(RemoteAccessPolicies.Read, StringComparer.Ordinal) == false
				|| permissions.Contains(RemoteAccessPolicies.Write, StringComparer.Ordinal) == false
				|| permissions.Any(permission => permission is not (RemoteAccessPolicies.Read or RemoteAccessPolicies.Write or RemoteAccessPolicies.SchedulerControl));
			if (invalidIdentity || invalidHash || invalidExpiry || invalidPermissions
				|| subjects.Add(subject) == false || hashes.Add(hash) == false
				|| section["Token"] is not null || section["Secret"] is not null)
			{
				throw InvalidCredential();
			}
			credentials.Add(new(subject, name, Convert.FromHexString(hash), expiresAtUtc, Array.AsReadOnly(permissions)));
		}
		return new(true, credentials.AsReadOnly());
	}

	// Never include a supplied value, hash, expiry or credential index in startup diagnostics.
	private static InvalidOperationException InvalidCredential() =>
		new("RemoteAccess credential configuration is invalid; configure unique subjects/hashes, UTC expiry and research permissions.");
}

/// <summary>Validated process-local configuration. Rotation/revocation takes effect on server restart.</summary>
internal sealed record RemoteAccessProfile(bool AuthEnabled, IReadOnlyList<ResearcherCredential> Credentials);

internal sealed record ResearcherCredential(string Subject, string DisplayName, byte[] TokenHash,
	DateTime ExpiresAtUtc, IReadOnlyList<string> Permissions);
