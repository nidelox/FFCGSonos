using Azure.Core;
using Azure.Identity;

namespace OfficeSonos.Api.Authorization;

public static class AzureCredentialFactory
{
    public static TokenCredential Create(IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            return new DefaultAzureCredential();
        }

        return new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);
    }

    public static Uri RequireHttpsUri(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query))
        {
            throw new InvalidOperationException($"{key} must be an absolute HTTPS URI without embedded credentials.");
        }

        return uri;
    }
}
