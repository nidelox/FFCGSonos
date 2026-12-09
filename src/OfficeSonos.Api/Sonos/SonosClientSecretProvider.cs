using Azure.Security.KeyVault.Secrets;

namespace OfficeSonos.Api.Sonos;

public interface ISonosClientSecretProvider
{
    Task<string> GetSecretAsync(CancellationToken cancellationToken);
}

public sealed class ConfigurationSonosClientSecretProvider(IConfiguration configuration)
    : ISonosClientSecretProvider
{
    public Task<string> GetSecretAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var secret = configuration["Sonos:ClientSecret"];
        return !string.IsNullOrWhiteSpace(secret)
            ? Task.FromResult(secret)
            : throw new SonosAuthorizationNotConfiguredException(
                "Configure Sonos:ClientSecret for local development.");
    }
}

public sealed class KeyVaultSonosClientSecretProvider(
    SecretClient secretClient,
    string secretName) : ISonosClientSecretProvider
{
    public async Task<string> GetSecretAsync(CancellationToken cancellationToken)
    {
        var secret = await secretClient.GetSecretAsync(
            secretName,
            cancellationToken: cancellationToken);
        return !string.IsNullOrWhiteSpace(secret.Value.Value)
            ? secret.Value.Value
            : throw new InvalidDataException("The Sonos client secret is empty in Key Vault.");
    }
}
