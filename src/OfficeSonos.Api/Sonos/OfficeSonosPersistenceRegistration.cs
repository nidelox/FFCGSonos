using Azure.Core;
using Azure.Security.KeyVault.Secrets;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.DataProtection;
using OfficeSonos.Api.Authorization;

namespace OfficeSonos.Api.Sonos;

public static class OfficeSonosPersistenceRegistration
{
    public static IServiceCollection AddOfficeSonosPersistence(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        TokenCredential credential)
    {
        var isDevelopment = environment.IsDevelopment();
        var hasConnectionPersistenceConfiguration =
            !string.IsNullOrWhiteSpace(configuration["Sonos:Connection:BlobServiceUri"])
            || !string.IsNullOrWhiteSpace(configuration["Sonos:Connection:ConnectionString"])
            || !string.IsNullOrWhiteSpace(configuration["DataProtection:KeyBlobUri"])
            || !string.IsNullOrWhiteSpace(configuration["DataProtection:KeyVaultKeyUri"]);

        if (!isDevelopment || hasConnectionPersistenceConfiguration)
        {
            RegisterDurableConnectionStore(services, configuration, isDevelopment, credential);
        }
        else
        {
            var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localApplicationData))
            {
                var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrWhiteSpace(userProfile))
                {
                    throw new InvalidOperationException(
                        "A user profile is required for protected local Sonos connection storage.");
                }

                localApplicationData = OperatingSystem.IsWindows()
                    ? Path.Combine(userProfile, "AppData", "Local")
                    : Path.Combine(userProfile, ".local", "share");
            }

            var localConnectionBlob = new FileOfficeSonosConnectionBlob(
                Path.Combine(localApplicationData, "OfficeSonosController", "connection.json"));
            services.AddDataProtection()
                .SetApplicationName("OfficeSonosController");
            services.AddSingleton<IOfficeSonosConnectionStore>(serviceProvider =>
                new ProtectedOfficeSonosConnectionStore(
                    localConnectionBlob,
                    serviceProvider
                        .GetRequiredService<IDataProtectionProvider>()
                        .CreateProtector(ProtectedOfficeSonosConnectionStore.ProtectionPurpose)));
        }

        RegisterClientSecretProvider(services, configuration, isDevelopment, credential);
        return services;
    }

    private static void RegisterDurableConnectionStore(
        IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment,
        TokenCredential credential)
    {
        var connectionString = configuration["Sonos:Connection:ConnectionString"];
        var blobServiceUriValue = configuration["Sonos:Connection:BlobServiceUri"];
        if (!string.IsNullOrWhiteSpace(connectionString) && !isDevelopment)
        {
            throw new InvalidOperationException(
                "Sonos:Connection:ConnectionString is only supported in Development.");
        }

        if (!string.IsNullOrWhiteSpace(connectionString)
            && !string.IsNullOrWhiteSpace(blobServiceUriValue))
        {
            throw new InvalidOperationException(
                "Configure either Sonos:Connection:ConnectionString or Sonos:Connection:BlobServiceUri, not both.");
        }

        BlobServiceClient blobServiceClient;
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            blobServiceClient = new BlobServiceClient(connectionString);
        }
        else
        {
            var blobServiceUri = AzureCredentialFactory.RequireHttpsUri(
                configuration,
                "Sonos:Connection:BlobServiceUri");
            blobServiceClient = new BlobServiceClient(blobServiceUri, credential);
        }

        var containerName = configuration["Sonos:Connection:Container"] ?? "office-sonos-connections";
        var blobName = configuration["Sonos:Connection:BlobName"] ?? "office-connection.json";
        var connectionContainer = blobServiceClient.GetBlobContainerClient(containerName);
        var connectionBlob = connectionContainer.GetBlobClient(blobName);

        var keyBlobUri = AzureCredentialFactory.RequireHttpsUri(
            configuration,
            "DataProtection:KeyBlobUri");
        if (Uri.Compare(
                connectionBlob.Uri,
                keyBlobUri,
                UriComponents.AbsoluteUri,
                UriFormat.SafeUnescaped,
                StringComparison.OrdinalIgnoreCase) == 0)
        {
            throw new InvalidOperationException(
                "DataProtection:KeyBlobUri must identify a different blob from the Sonos connection.");
        }

        var keyVaultKeyUri = AzureCredentialFactory.RequireHttpsUri(
            configuration,
            "DataProtection:KeyVaultKeyUri");

        services.AddDataProtection()
            .SetApplicationName("OfficeSonosController")
            .PersistKeysToAzureBlobStorage(new BlobClient(keyBlobUri, credential))
            .ProtectKeysWithAzureKeyVault(keyVaultKeyUri, credential);
        services.AddSingleton<IOfficeSonosConnectionStore>(serviceProvider =>
            new ProtectedOfficeSonosConnectionStore(
                new AzureBlobOfficeSonosConnectionBlob(connectionContainer, blobName),
                serviceProvider
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector(ProtectedOfficeSonosConnectionStore.ProtectionPurpose)));
    }

    private static void RegisterClientSecretProvider(
        IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment,
        TokenCredential credential)
    {
        if (!isDevelopment && !string.IsNullOrWhiteSpace(configuration["Sonos:ClientSecret"]))
        {
            throw new InvalidOperationException(
                "Do not configure Sonos:ClientSecret outside Development; store it in Key Vault instead.");
        }

        var vaultUriValue = configuration["KeyVault:VaultUri"];
        var secretName = configuration["KeyVault:SonosClientSecretName"];
        if (string.IsNullOrWhiteSpace(vaultUriValue) && string.IsNullOrWhiteSpace(secretName))
        {
            if (!isDevelopment)
            {
                throw new InvalidOperationException(
                    "Configure KeyVault:VaultUri and KeyVault:SonosClientSecretName for the Sonos client secret.");
            }

            services.AddSingleton<ISonosClientSecretProvider, ConfigurationSonosClientSecretProvider>();
            return;
        }

        var vaultUri = AzureCredentialFactory.RequireHttpsUri(configuration, "KeyVault:VaultUri");
        if (string.IsNullOrWhiteSpace(secretName))
        {
            throw new InvalidOperationException("Configure KeyVault:SonosClientSecretName.");
        }

        if (string.IsNullOrWhiteSpace(configuration["Sonos:ClientId"]))
        {
            throw new InvalidOperationException("Configure Sonos:ClientId.");
        }

        if (!Uri.TryCreate(configuration["Sonos:RedirectUri"], UriKind.Absolute, out var redirectUri)
            || redirectUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Sonos:RedirectUri must be an absolute HTTPS URL.");
        }

        services.AddSingleton<ISonosClientSecretProvider>(
            new KeyVaultSonosClientSecretProvider(new SecretClient(vaultUri, credential), secretName));
    }
}
