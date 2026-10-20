namespace Roblox.Trends.Desktop.Configuration;

internal sealed class BackendOptions
{
    public const string SectionName = "Backend";

    public string ProfileName { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 30;

    public static bool HasValidAddress(BackendOptions options)
    {
        return Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out Uri? address)
            && (address.Scheme == Uri.UriSchemeHttps
                || (address.Scheme == Uri.UriSchemeHttp && address.IsLoopback))
            && string.IsNullOrEmpty(address.UserInfo)
            && string.IsNullOrEmpty(address.Query)
            && string.IsNullOrEmpty(address.Fragment);
    }
}
