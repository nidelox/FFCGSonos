using System.Text;
using Azure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Tests;

public sealed class OfficeSonosConnectionStoreTests
{
    [Fact]
    public async Task EncryptedConnectionSurvivesStoreAndProviderRecreation()
    {
        var keyDirectory = Path.Combine(Path.GetTempPath(), $"office-sonos-keys-{Guid.NewGuid():N}");
        Directory.CreateDirectory(keyDirectory);
        try
        {
            var connectionPath = Path.Combine(keyDirectory, "connection.json");
            var blob = new FileOfficeSonosConnectionBlob(connectionPath);
            var connection = new OfficeSonosConnection(
                "office-household",
                new SonosTokenSet(
                    "access-token-value",
                    "refresh-token-value",
                    DateTimeOffset.UtcNow.AddHours(1),
                    "playback-control-all"),
                DateTimeOffset.UtcNow);

            var firstProvider = CreateDataProtectionProvider(keyDirectory);
            var firstStore = CreateStore(blob, firstProvider);
            await firstStore.ReplaceAsync(connection, CancellationToken.None);

            var persistedContents = await File.ReadAllTextAsync(connectionPath);
            Assert.DoesNotContain("office-household", persistedContents, StringComparison.Ordinal);
            Assert.DoesNotContain("access-token-value", persistedContents, StringComparison.Ordinal);
            Assert.DoesNotContain("refresh-token-value", persistedContents, StringComparison.Ordinal);

            var restartedProvider = CreateDataProtectionProvider(keyDirectory);
            var restartedStore = CreateStore(blob, restartedProvider);
            var recoveredConnection = await restartedStore.GetCurrentAsync(CancellationToken.None);

            Assert.Equal(connection, recoveredConnection);
        }
        finally
        {
            Directory.Delete(keyDirectory, recursive: true);
        }
    }

    [Fact]
    public void ProductionRequiresDurableStorageConfiguration()
    {
        var configuration = new ConfigurationBuilder().Build();
        var environment = new TestHostEnvironment(Environments.Production);
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddOfficeSonosPersistence(
                configuration,
                environment,
                new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)));

        Assert.Contains("Sonos:Connection:BlobServiceUri", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionRejectsNonHttpsBlobConfiguration()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Sonos:Connection:BlobServiceUri"] = "http://storage.example.test",
        });
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddOfficeSonosPersistence(
                configuration,
                new TestHostEnvironment(Environments.Production),
                new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)));

        Assert.Contains("absolute HTTPS URI", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionRequiresAKeyVaultSecretName()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Sonos:Connection:BlobServiceUri"] = "https://storage.example.test",
            ["DataProtection:KeyBlobUri"] = "https://storage.example.test/keys/dataprotection.xml",
            ["DataProtection:KeyVaultKeyUri"] = "https://vault.example.test/keys/office-sonos",
            ["KeyVault:VaultUri"] = "https://vault.example.test",
            ["Sonos:ClientId"] = "sonos-client-id",
            ["Sonos:RedirectUri"] = "https://office.example.test/api/sonos/callback",
        });
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddOfficeSonosPersistence(
                configuration,
                new TestHostEnvironment(Environments.Production),
                new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)));

        Assert.Contains("KeyVault:SonosClientSecretName", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionRejectsSonosClientSecretInApplicationConfiguration()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Sonos:Connection:BlobServiceUri"] = "https://storage.example.test",
            ["DataProtection:KeyBlobUri"] = "https://storage.example.test/keys/dataprotection.xml",
            ["DataProtection:KeyVaultKeyUri"] = "https://vault.example.test/keys/office-sonos",
            ["Sonos:ClientSecret"] = "should-not-be-configured",
        });
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddOfficeSonosPersistence(
                configuration,
                new TestHostEnvironment(Environments.Production),
                new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)));

        Assert.Contains("store it in Key Vault", exception.Message, StringComparison.Ordinal);
    }

    private static IDataProtectionProvider CreateDataProtectionProvider(string keyDirectory) =>
        DataProtectionProvider.Create(
            new DirectoryInfo(keyDirectory),
            builder => builder.SetApplicationName("OfficeSonosController"));

    private static ProtectedOfficeSonosConnectionStore CreateStore(
        IOfficeSonosConnectionBlob blob,
        IDataProtectionProvider provider) =>
        new(blob, provider.CreateProtector(ProtectedOfficeSonosConnectionStore.ProtectionPurpose));

    private static IConfiguration CreateConfiguration(IDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "OfficeSonos.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
