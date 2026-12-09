using System.Security.Cryptography;
using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.DataProtection;

namespace OfficeSonos.Api.Sonos;

public sealed record OfficeSonosConnection(
    string HouseholdId,
    SonosTokenSet Tokens,
    DateTimeOffset ConnectedAt);

public interface IOfficeSonosConnectionStore
{
    Task<OfficeSonosConnection?> GetCurrentAsync(CancellationToken cancellationToken);
    Task ReplaceAsync(OfficeSonosConnection connection, CancellationToken cancellationToken);
}

public sealed class InMemoryOfficeSonosConnectionStore : IOfficeSonosConnectionStore
{
    private OfficeSonosConnection? _connection;

    public Task<OfficeSonosConnection?> GetCurrentAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Volatile.Read(ref _connection));

    public Task ReplaceAsync(OfficeSonosConnection connection, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _connection, connection);
        return Task.CompletedTask;
    }
}

public interface IOfficeSonosConnectionBlob
{
    Task<byte[]?> DownloadAsync(CancellationToken cancellationToken);
    Task UploadAsync(byte[] content, CancellationToken cancellationToken);
}

public sealed class AzureBlobOfficeSonosConnectionBlob(
    BlobContainerClient containerClient,
    string blobName) : IOfficeSonosConnectionBlob
{
    public async Task<byte[]?> DownloadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var download = await containerClient
                .GetBlobClient(blobName)
                .DownloadContentAsync(cancellationToken);
            return download.Value.Content.ToArray();
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    public async Task UploadAsync(byte[] content, CancellationToken cancellationToken)
    {
        await containerClient.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
        await containerClient.GetBlobClient(blobName).UploadAsync(
            BinaryData.FromBytes(content),
            overwrite: true,
            cancellationToken);
    }
}

public sealed class ProtectedOfficeSonosConnectionStore(
    IOfficeSonosConnectionBlob connectionBlob,
    IDataProtector protector) : IOfficeSonosConnectionStore
{
    public const string ProtectionPurpose = "OfficeSonos.SharedConnection.v1";

    public async Task<OfficeSonosConnection?> GetCurrentAsync(CancellationToken cancellationToken)
    {
        var protectedContent = await connectionBlob.DownloadAsync(cancellationToken);
        if (protectedContent is null)
        {
            return null;
        }

        byte[] content;
        try
        {
            content = protector.Unprotect(protectedContent);
        }
        catch (CryptographicException exception)
        {
            throw new InvalidDataException("The stored Sonos connection cannot be decrypted.", exception);
        }

        try
        {
            return JsonSerializer.Deserialize<OfficeSonosConnection>(content)
                ?? throw new InvalidDataException("The stored Sonos connection is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The stored Sonos connection is invalid.", exception);
        }
    }

    public async Task ReplaceAsync(
        OfficeSonosConnection connection,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var content = JsonSerializer.SerializeToUtf8Bytes(connection);
        await connectionBlob.UploadAsync(protector.Protect(content), cancellationToken);
    }
}

public sealed class FileOfficeSonosConnectionBlob(string filePath) : IOfficeSonosConnectionBlob
{
    public async Task<byte[]?> DownloadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        return await File.ReadAllBytesAsync(filePath, cancellationToken);
    }

    public async Task UploadAsync(byte[] content, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(filePath)
            ?? throw new InvalidOperationException("The local Sonos connection path has no parent directory.");
        Directory.CreateDirectory(directory);

        var temporaryPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(temporaryPath, content, cancellationToken);
        File.Move(temporaryPath, filePath, overwrite: true);
    }
}
