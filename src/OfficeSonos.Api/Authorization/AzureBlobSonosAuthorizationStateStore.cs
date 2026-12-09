using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace OfficeSonos.Api.Authorization;

public sealed class AzureBlobSonosAuthorizationStateStore(BlobContainerClient containerClient)
    : ISonosAuthorizationStateStore
{
    private const string BlobPrefix = "sonos-oauth-state/";

    public async Task CreateAsync(
        string state,
        string browserBinding,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        await containerClient.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
        var stateHash = Hash(state);
        var transaction = new AuthorizationTransaction(Hash(browserBinding), expiresAt);
        var content = BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(transaction));
        var blob = containerClient.GetBlobClient($"{BlobPrefix}{stateHash}");

        try
        {
            await blob.UploadAsync(
                content,
                new BlobUploadOptions
                {
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                },
                cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status == 412)
        {
            throw new InvalidOperationException("The generated Sonos authorization state already exists.", exception);
        }
    }

    public async Task<SonosAuthorizationStateResult> ConsumeAsync(
        string state,
        string browserBinding,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var blob = containerClient.GetBlobClient($"{BlobPrefix}{Hash(state)}");
        BlobDownloadResult download;

        try
        {
            download = (await blob.DownloadContentAsync(cancellationToken)).Value;
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return SonosAuthorizationStateResult.NotFoundOrAlreadyConsumed;
        }

        var transaction = download.Content.ToObjectFromJson<AuthorizationTransaction>();
        if (transaction is null)
        {
            throw new InvalidDataException("The stored Sonos authorization transaction is invalid.");
        }

        var actualBindingHash = Convert.FromHexString(Hash(browserBinding));
        var expectedBindingHash = Convert.FromHexString(transaction.BrowserBindingHash);
        if (!CryptographicOperations.FixedTimeEquals(actualBindingHash, expectedBindingHash))
        {
            return SonosAuthorizationStateResult.BrowserMismatch;
        }

        var result = transaction.ExpiresAt <= now
            ? SonosAuthorizationStateResult.Expired
            : SonosAuthorizationStateResult.Consumed;

        try
        {
            await blob.DeleteAsync(
                DeleteSnapshotsOption.None,
                new BlobRequestConditions { IfMatch = download.Details.ETag },
                cancellationToken);
            return result;
        }
        catch (RequestFailedException exception) when (exception.Status is 404 or 412)
        {
            return SonosAuthorizationStateResult.NotFoundOrAlreadyConsumed;
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed record AuthorizationTransaction(string BrowserBindingHash, DateTimeOffset ExpiresAt);
}

public static class SonosAuthorizationStateStoreRegistration
{
    public static IServiceCollection AddSonosAuthorizationStateStore(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        TokenCredential credential)
    {
        var containerName = configuration["Sonos:AuthorizationState:Container"] ?? "sonos-authorization-state";
        var connectionString = configuration["Sonos:AuthorizationState:ConnectionString"];
        var serviceUri = configuration["Sonos:AuthorizationState:BlobServiceUri"];

        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "Sonos:AuthorizationState:ConnectionString is only supported in Development.");
            }

            var container = new BlobServiceClient(connectionString).GetBlobContainerClient(containerName);
            services.AddSingleton<ISonosAuthorizationStateStore>(
                new AzureBlobSonosAuthorizationStateStore(container));
        }
        else if (!string.IsNullOrWhiteSpace(serviceUri))
        {
            var blobServiceUri = AzureCredentialFactory.RequireHttpsUri(
                configuration,
                "Sonos:AuthorizationState:BlobServiceUri");
            var container = new BlobServiceClient(blobServiceUri, credential)
                .GetBlobContainerClient(containerName);
            services.AddSingleton<ISonosAuthorizationStateStore>(
                new AzureBlobSonosAuthorizationStateStore(container));
        }
        else if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                "Configure Sonos:AuthorizationState:BlobServiceUri for durable authorization state.");
        }
        else
        {
            services.AddSingleton<ISonosAuthorizationStateStore, UnconfiguredSonosAuthorizationStateStore>();
        }

        return services;
    }
}

public sealed class UnconfiguredSonosAuthorizationStateStore : ISonosAuthorizationStateStore
{
    private static SonosAuthorizationStateStoreUnavailableException CreateException() =>
        new("Configure Sonos:AuthorizationState:BlobServiceUri or Sonos:AuthorizationState:ConnectionString.");

    public Task CreateAsync(
        string state,
        string browserBinding,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken) => throw CreateException();

    public Task<SonosAuthorizationStateResult> ConsumeAsync(
        string state,
        string browserBinding,
        DateTimeOffset now,
        CancellationToken cancellationToken) => throw CreateException();
}
