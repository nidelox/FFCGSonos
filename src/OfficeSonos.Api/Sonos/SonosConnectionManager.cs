namespace OfficeSonos.Api.Sonos;

public interface ISonosConnectionManager
{
    Task<OfficeSonosConnection?> GetUsableConnectionAsync(CancellationToken cancellationToken);
}

public sealed class SonosConnectionRequiresAuthorizationException(
    string message,
    Exception? innerException = null) : Exception(message, innerException);

public sealed class SonosConnectionManager(
    IOfficeSonosConnectionStore connectionStore,
    ISonosAuthorizationClient authorizationClient,
    TimeProvider timeProvider) : ISonosConnectionManager
{
    private static readonly TimeSpan RefreshLeadTime = TimeSpan.FromMinutes(2);

    public async Task<OfficeSonosConnection?> GetUsableConnectionAsync(CancellationToken cancellationToken)
    {
        var current = await connectionStore.ReadSnapshotAsync(cancellationToken);
        if (current.Connection is null)
        {
            return null;
        }

        ThrowIfReauthorizationRequired(current.Connection);
        if (IsAccessTokenUsable(current.Connection))
        {
            return current.Connection;
        }

        await using var lease = await connectionStore.AcquireLeaseAsync(cancellationToken);
        var latest = await connectionStore.ReadSnapshotAsync(lease, cancellationToken);
        if (latest.Connection is null)
        {
            return null;
        }

        ThrowIfReauthorizationRequired(latest.Connection);
        if (IsAccessTokenUsable(latest.Connection))
        {
            return latest.Connection;
        }

        try
        {
            var refreshedTokens = await authorizationClient.RefreshAccessTokenAsync(
                latest.Connection.Tokens,
                cancellationToken);
            var refreshedConnection = latest.Connection with { Tokens = refreshedTokens };
            await connectionStore.ReplaceAsync(
                refreshedConnection,
                latest,
                lease,
                cancellationToken);
            return refreshedConnection;
        }
        catch (SonosAuthorizationRevokedException exception)
        {
            var revokedConnection = latest.Connection with { RequiresReauthorization = true };
            await connectionStore.ReplaceAsync(revokedConnection, latest, lease, cancellationToken);
            throw new SonosConnectionRequiresAuthorizationException(
                "The Sonos authorization was revoked. An administrator must reconnect the office system.",
                exception);
        }
    }

    private bool IsAccessTokenUsable(OfficeSonosConnection connection) =>
        connection.Tokens.AccessTokenExpiresAt > timeProvider.GetUtcNow() + RefreshLeadTime;

    private static void ThrowIfReauthorizationRequired(OfficeSonosConnection connection)
    {
        if (connection.RequiresReauthorization)
        {
            throw new SonosConnectionRequiresAuthorizationException(
                "The Sonos authorization is no longer valid. An administrator must reconnect the office system.");
        }
    }
}
