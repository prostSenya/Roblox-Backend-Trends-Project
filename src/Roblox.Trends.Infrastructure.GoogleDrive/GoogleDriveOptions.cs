namespace Roblox.Trends.Infrastructure.GoogleDrive;

public sealed class GoogleDriveOptions
{
	public const string RequiredScope = "https://www.googleapis.com/auth/drive.file";
	public string? AccessToken { get; set; }
	public string? FolderId { get; set; }
	public bool CredentialsConfigured => string.IsNullOrWhiteSpace(AccessToken) == false;
}
