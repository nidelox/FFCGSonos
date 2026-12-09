using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;

namespace OfficeSonos.Api.Sonos;

public sealed class AzureBlobOfficeSonosConnectionBlob(
    BlobContainerClient containerClient,
    string blobName) : IOfficeSonosConnectionBlob
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(60);
    private readonly BlobClient _blobClient = containerClient.GetBlobClient(blobName);

    public async Task<IOfficeSonosConnectionLease> AcquireLeaseAsync(CancellationToken cancellationToken)
    {
        await containerClient.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
        await EnsureConnectionBlobExistsAsync(cancellationToken);

        var leaseClient = _blobClient.GetBlobLeaseClient();
        while (true)
        {
            try
            {
                var lease = await leaseClient.AcquireAsync(
                    LeaseDuration,
                    cancellationToken: cancellationToken);
                return new AzureBlobOfficeSonosConnectionLease(leaseClient, lease.Value.LeaseId, this);
            }
            catch (RequestFailedException exception) when (exception.Status is 409 or 412)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
            }
        }
    }

    public async Task<ConnectionBlobSnapshot> ReadAsync(
        IOfficeSonosConnectionLease? lease,
        CancellationToken cancellationToken)
    {
        try
        {
            var leaseId = GetLeaseId(lease);
            var options = new BlobDownloadOptions
            {
                Conditions = leaseId is null ? null : new BlobRequestConditions { LeaseId = leaseId },
            };
            var response = await _blobClient.DownloadContentAsync(options, cancellationToken);
            var download = response.Value;
            return new ConnectionBlobSnapshot(
                download.Content.ToArray(),
                download.Details.ETag.ToString());
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return new ConnectionBlobSnapshot(null, null);
        }
        catch (RequestFailedException exception) when (exception.Status is 409 or 412)
        {
            throw new SonosConnectionLeaseLostException(
                "The Sonos connection lease was lost while reading the connection.",
                exception);
        }
    }

    public async Task WriteAsync(
        byte[] content,
        string? expectedETag,
        IOfficeSonosConnectionLease lease,
        CancellationToken cancellationToken)
    {
        var leaseId = GetLeaseId(lease);
        if (string.IsNullOrWhiteSpace(expectedETag) || string.IsNullOrWhiteSpace(leaseId))
        {
            throw new SonosConnectionLeaseLostException(
                "A valid lease and ETag are required to replace the Sonos connection.");
        }

        try
        {
            await _blobClient.UploadAsync(
                BinaryData.FromBytes(content),
                new BlobUploadOptions
                {
                    Conditions = new BlobRequestConditions
                    {
                        IfMatch = new ETag(expectedETag),
                        LeaseId = leaseId,
                    },
                },
                cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status is 409 or 412)
        {
            if (IsLeaseFailure(exception))
            {
                throw new SonosConnectionLeaseLostException(
                    "The Sonos connection lease was lost before the conditional update.",
                    exception);
            }

            throw new SonosConnectionConcurrencyException(
                "The Sonos connection lease or ETag changed before the conditional update.",
                exception);
        }
    }

    private string? GetLeaseId(IOfficeSonosConnectionLease? lease)
    {
        if (lease is null)
        {
            return null;
        }

        lease.ThrowIfLost();
        return lease is AzureBlobOfficeSonosConnectionLease azureLease && azureLease.BelongsTo(this)
            ? azureLease.LeaseId
            : throw new SonosConnectionLeaseLostException("The Azure Blob lease is invalid for this connection.");
    }

    private static bool IsLeaseFailure(RequestFailedException exception) =>
        exception.ErrorCode is "LeaseIdMismatchWithBlobOperation"
            or "LeaseNotPresentWithBlobOperation"
            or "LeaseLost";

    private async Task EnsureConnectionBlobExistsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _blobClient.UploadAsync(
                BinaryData.FromBytes([]),
                new BlobUploadOptions
                {
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                },
                cancellationToken);
        }
        catch (RequestFailedException exception) when (
            exception.Status == 412
            || exception is { Status: 409, ErrorCode: "BlobAlreadyExists" })
        {
            return;
        }
    }
}

internal sealed class AzureBlobOfficeSonosConnectionLease : IOfficeSonosConnectionLease
{
    private static readonly TimeSpan RenewalInterval = TimeSpan.FromSeconds(20);
    private readonly BlobLeaseClient _leaseClient;
    private readonly CancellationTokenSource _renewalCancellation = new();
    private readonly Task _renewalTask;
    private Exception? _renewalFailure;
    private int _disposed;

    private readonly object _owner;

    public AzureBlobOfficeSonosConnectionLease(BlobLeaseClient leaseClient, string leaseId, object owner)
    {
        _leaseClient = leaseClient;
        LeaseId = leaseId;
        _owner = owner;
        _renewalTask = RenewLeaseAsync(_renewalCancellation.Token);
    }

    public string LeaseId { get; }
    public bool BelongsTo(object expectedOwner) => ReferenceEquals(_owner, expectedOwner);

    public void ThrowIfLost()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            throw new SonosConnectionLeaseLostException("The Sonos connection lease is no longer active.");
        }

        if (Volatile.Read(ref _renewalFailure) is { } failure)
        {
            throw new SonosConnectionLeaseLostException(
                "The Sonos connection lease could not be renewed.",
                failure);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _renewalCancellation.Cancel();
        try
        {
            await _renewalTask;
            if (Volatile.Read(ref _renewalFailure) is null)
            {
                await _leaseClient.ReleaseAsync(cancellationToken: CancellationToken.None);
            }
        }
        finally
        {
            _renewalCancellation.Dispose();
        }
    }

    private async Task RenewLeaseAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(RenewalInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await _leaseClient.RenewAsync(cancellationToken: cancellationToken);
            }
        }
        catch (RequestFailedException exception)
        {
            Interlocked.CompareExchange(ref _renewalFailure, exception, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }
}
