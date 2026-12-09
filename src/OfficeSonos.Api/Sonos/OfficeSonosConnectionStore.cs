using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace OfficeSonos.Api.Sonos;

public sealed record OfficeSonosConnection(
    string HouseholdId,
    SonosTokenSet Tokens,
    DateTimeOffset ConnectedAt,
    bool RequiresReauthorization = false);

public sealed record OfficeSonosConnectionSnapshot(
    OfficeSonosConnection? Connection,
    string? ETag);

public sealed class SonosConnectionLeaseLostException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class SonosConnectionConcurrencyException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public interface IOfficeSonosConnectionLease : IAsyncDisposable
{
    void ThrowIfLost();
}

public interface IOfficeSonosConnectionStore
{
    Task<IOfficeSonosConnectionLease> AcquireLeaseAsync(CancellationToken cancellationToken);
    Task<OfficeSonosConnectionSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken);
    Task<OfficeSonosConnectionSnapshot> ReadSnapshotAsync(
        IOfficeSonosConnectionLease lease,
        CancellationToken cancellationToken);
    Task ReplaceAsync(
        OfficeSonosConnection connection,
        OfficeSonosConnectionSnapshot expectedSnapshot,
        IOfficeSonosConnectionLease lease,
        CancellationToken cancellationToken);
    Task<OfficeSonosConnection?> GetCurrentAsync(CancellationToken cancellationToken);
    Task ReplaceAsync(OfficeSonosConnection connection, CancellationToken cancellationToken);
}

public sealed class InMemoryOfficeSonosConnectionStore : IOfficeSonosConnectionStore
{
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _leaseSemaphore = new(1, 1);
    private OfficeSonosConnection? _connection;
    private string? _etag;

    public async Task<IOfficeSonosConnectionLease> AcquireLeaseAsync(CancellationToken cancellationToken)
    {
        await _leaseSemaphore.WaitAsync(cancellationToken);
        return new LocalOfficeSonosConnectionLease(this, _leaseSemaphore);
    }

    public Task<OfficeSonosConnectionSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            return Task.FromResult(new OfficeSonosConnectionSnapshot(_connection, _etag));
        }
    }

    public Task<OfficeSonosConnectionSnapshot> ReadSnapshotAsync(
        IOfficeSonosConnectionLease lease,
        CancellationToken cancellationToken)
    {
        EnsureLease(lease);
        return ReadSnapshotAsync(cancellationToken);
    }

    public Task ReplaceAsync(
        OfficeSonosConnection connection,
        OfficeSonosConnectionSnapshot expectedSnapshot,
        IOfficeSonosConnectionLease lease,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        EnsureLease(lease);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            if (!string.Equals(expectedSnapshot.ETag, _etag, StringComparison.Ordinal))
            {
                throw new SonosConnectionConcurrencyException(
                    "The Sonos connection changed before the conditional update.");
            }

            _connection = connection;
            _etag = Guid.NewGuid().ToString("N");
        }

        return Task.CompletedTask;
    }

    public async Task<OfficeSonosConnection?> GetCurrentAsync(CancellationToken cancellationToken) =>
        (await ReadSnapshotAsync(cancellationToken)).Connection;

    public async Task ReplaceAsync(OfficeSonosConnection connection, CancellationToken cancellationToken)
    {
        await using var lease = await AcquireLeaseAsync(cancellationToken);
        var snapshot = await ReadSnapshotAsync(lease, cancellationToken);
        await ReplaceAsync(connection, snapshot, lease, cancellationToken);
    }

    private void EnsureLease(IOfficeSonosConnectionLease lease)
    {
        lease.ThrowIfLost();
        if (lease is not LocalOfficeSonosConnectionLease localLease || !localLease.BelongsTo(this))
        {
            throw new SonosConnectionLeaseLostException("The Sonos connection lease is not valid for this store.");
        }
    }
}

public interface IOfficeSonosConnectionBlob
{
    Task<IOfficeSonosConnectionLease> AcquireLeaseAsync(CancellationToken cancellationToken);
    Task<ConnectionBlobSnapshot> ReadAsync(
        IOfficeSonosConnectionLease? lease,
        CancellationToken cancellationToken);
    Task WriteAsync(
        byte[] content,
        string? expectedETag,
        IOfficeSonosConnectionLease lease,
        CancellationToken cancellationToken);
}

public sealed record ConnectionBlobSnapshot(byte[]? Content, string? ETag);

public sealed class ProtectedOfficeSonosConnectionStore(
    IOfficeSonosConnectionBlob connectionBlob,
    IDataProtector protector) : IOfficeSonosConnectionStore
{
    public const string ProtectionPurpose = "OfficeSonos.SharedConnection.v1";

    public Task<IOfficeSonosConnectionLease> AcquireLeaseAsync(CancellationToken cancellationToken) =>
        connectionBlob.AcquireLeaseAsync(cancellationToken);

    public async Task<OfficeSonosConnectionSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken) =>
        await ReadStoredSnapshotAsync(lease: null, cancellationToken);

    public async Task<OfficeSonosConnectionSnapshot> ReadSnapshotAsync(
        IOfficeSonosConnectionLease lease,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        lease.ThrowIfLost();
        return await ReadStoredSnapshotAsync(lease, cancellationToken);
    }

    public async Task ReplaceAsync(
        OfficeSonosConnection connection,
        OfficeSonosConnectionSnapshot expectedSnapshot,
        IOfficeSonosConnectionLease lease,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(expectedSnapshot);
        ArgumentNullException.ThrowIfNull(lease);
        lease.ThrowIfLost();

        var content = JsonSerializer.SerializeToUtf8Bytes(connection);
        await connectionBlob.WriteAsync(
            protector.Protect(content),
            expectedSnapshot.ETag,
            lease,
            cancellationToken);
    }

    public async Task<OfficeSonosConnection?> GetCurrentAsync(CancellationToken cancellationToken) =>
        (await ReadSnapshotAsync(cancellationToken)).Connection;

    public async Task ReplaceAsync(OfficeSonosConnection connection, CancellationToken cancellationToken)
    {
        await using var lease = await AcquireLeaseAsync(cancellationToken);
        var snapshot = await ReadSnapshotAsync(lease, cancellationToken);
        await ReplaceAsync(connection, snapshot, lease, cancellationToken);
    }

    private async Task<OfficeSonosConnectionSnapshot> ReadStoredSnapshotAsync(
        IOfficeSonosConnectionLease? lease,
        CancellationToken cancellationToken)
    {
        var stored = await connectionBlob.ReadAsync(lease, cancellationToken);
        if (stored.Content is null || stored.Content.Length == 0)
        {
            return new OfficeSonosConnectionSnapshot(null, stored.ETag);
        }

        byte[] content;
        try
        {
            content = protector.Unprotect(stored.Content);
        }
        catch (CryptographicException exception)
        {
            throw new InvalidDataException("The stored Sonos connection cannot be decrypted.", exception);
        }

        try
        {
            var connection = JsonSerializer.Deserialize<OfficeSonosConnection>(content)
                ?? throw new InvalidDataException("The stored Sonos connection is empty.");
            return new OfficeSonosConnectionSnapshot(connection, stored.ETag);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The stored Sonos connection is invalid.", exception);
        }
    }
}

public sealed class FileOfficeSonosConnectionBlob(string filePath) : IOfficeSonosConnectionBlob
{
    private readonly SemaphoreSlim _leaseSemaphore = new(1, 1);

    public async Task<IOfficeSonosConnectionLease> AcquireLeaseAsync(CancellationToken cancellationToken)
    {
        await _leaseSemaphore.WaitAsync(cancellationToken);
        return new LocalOfficeSonosConnectionLease(this, _leaseSemaphore);
    }

    public async Task<ConnectionBlobSnapshot> ReadAsync(
        IOfficeSonosConnectionLease? lease,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (lease is not null)
        {
            EnsureLease(lease);
        }

        if (!File.Exists(filePath))
        {
            return new ConnectionBlobSnapshot(null, null);
        }

        var content = await File.ReadAllBytesAsync(filePath, cancellationToken);
        return new ConnectionBlobSnapshot(content, ETagFor(content));
    }

    public async Task WriteAsync(
        byte[] content,
        string? expectedETag,
        IOfficeSonosConnectionLease lease,
        CancellationToken cancellationToken)
    {
        EnsureLease(lease);
        var current = await ReadAsync(lease, cancellationToken);
        if (!string.Equals(current.ETag, expectedETag, StringComparison.Ordinal))
        {
            throw new SonosConnectionConcurrencyException(
                "The local Sonos connection changed before the conditional update.");
        }

        var directory = Path.GetDirectoryName(filePath)
            ?? throw new InvalidOperationException("The local Sonos connection path has no parent directory.");
        Directory.CreateDirectory(directory);

        var temporaryPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(temporaryPath, content, cancellationToken);
        File.Move(temporaryPath, filePath, overwrite: true);
    }

    private void EnsureLease(IOfficeSonosConnectionLease lease)
    {
        lease.ThrowIfLost();
        if (lease is not LocalOfficeSonosConnectionLease localLease || !localLease.BelongsTo(this))
        {
            throw new SonosConnectionLeaseLostException("The local Sonos connection lease is invalid.");
        }
    }

    private static string ETagFor(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content));
}

internal sealed class LocalOfficeSonosConnectionLease(object owner, SemaphoreSlim semaphore)
    : IOfficeSonosConnectionLease
{
    private int _disposed;

    public string? LeaseId => null;
    public bool BelongsTo(object expectedOwner) => ReferenceEquals(owner, expectedOwner);

    public void ThrowIfLost()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            throw new SonosConnectionLeaseLostException("The Sonos connection lease is no longer active.");
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            semaphore.Release();
        }

        return ValueTask.CompletedTask;
    }
}
