using System.Net;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Tests;

public sealed class SonosConnectionManagerTests
{
    [Fact]
    public async Task ConcurrentExpiredTokenRequestsRefreshOnceAndReturnLatestTokens()
    {
        var now = DateTimeOffset.UtcNow;
        var store = new InMemoryOfficeSonosConnectionStore();
        await store.ReplaceAsync(CreateConnection(now.AddSeconds(-1)), CancellationToken.None);
        var refreshStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRefresh = new TaskCompletionSource<SonosTokenSet>(TaskCreationOptions.RunContinuationsAsynchronously);
        var authorizationClient = new FakeSonosAuthorizationClient(async (_, cancellationToken) =>
        {
            refreshStarted.TrySetResult();
            return await releaseRefresh.Task.WaitAsync(cancellationToken);
        });
        var manager = new SonosConnectionManager(
            store,
            authorizationClient,
            new FixedTimeProvider(now));

        var firstRequest = manager.GetUsableConnectionAsync(CancellationToken.None);
        await refreshStarted.Task;
        var secondRequest = manager.GetUsableConnectionAsync(CancellationToken.None);
        releaseRefresh.SetResult(CreateTokenSet(now.AddHours(1), "rotated-refresh-token"));

        var connections = await Task.WhenAll(firstRequest, secondRequest);

        Assert.Equal(1, authorizationClient.RefreshCalls);
        Assert.All(connections, connection =>
        {
            Assert.NotNull(connection);
            Assert.Equal("refreshed-access-token", connection.Tokens.AccessToken);
            Assert.Equal("rotated-refresh-token", connection.Tokens.RefreshToken);
        });
        Assert.Equal("rotated-refresh-token", (await store.GetCurrentAsync(CancellationToken.None))!.Tokens.RefreshToken);
    }

    [Fact]
    public async Task RevokedRefreshTokenIsPersistedAsReauthorizationRequired()
    {
        var now = DateTimeOffset.UtcNow;
        var store = new InMemoryOfficeSonosConnectionStore();
        await store.ReplaceAsync(CreateConnection(now.AddSeconds(-1)), CancellationToken.None);
        var authorizationClient = new FakeSonosAuthorizationClient((_, _) =>
            throw new SonosAuthorizationRevokedException("invalid_grant"));
        var manager = new SonosConnectionManager(store, authorizationClient, new FixedTimeProvider(now));

        await Assert.ThrowsAsync<SonosConnectionRequiresAuthorizationException>(() =>
            manager.GetUsableConnectionAsync(CancellationToken.None));

        var persistedConnection = await store.GetCurrentAsync(CancellationToken.None);
        Assert.True(persistedConnection!.RequiresReauthorization);
        Assert.Equal("old-access-token", persistedConnection.Tokens.AccessToken);
        await Assert.ThrowsAsync<SonosConnectionRequiresAuthorizationException>(() =>
            manager.GetUsableConnectionAsync(CancellationToken.None));
        Assert.Equal(1, authorizationClient.RefreshCalls);
    }

    [Fact]
    public async Task TransientRefreshFailureDoesNotReplaceConnection()
    {
        var now = DateTimeOffset.UtcNow;
        var store = new InMemoryOfficeSonosConnectionStore();
        var original = CreateConnection(now.AddSeconds(-1));
        await store.ReplaceAsync(original, CancellationToken.None);
        var authorizationClient = new FakeSonosAuthorizationClient((_, _) =>
            throw new HttpRequestException("Temporary Sonos outage.", null, HttpStatusCode.ServiceUnavailable));
        var manager = new SonosConnectionManager(store, authorizationClient, new FixedTimeProvider(now));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() =>
            manager.GetUsableConnectionAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
        Assert.Equal(original, await store.GetCurrentAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ConditionalWriteRejectsStaleSnapshotAndLeaseLoss()
    {
        var store = new InMemoryOfficeSonosConnectionStore();
        await using var lease = await store.AcquireLeaseAsync(CancellationToken.None);
        var initial = await store.ReadSnapshotAsync(lease, CancellationToken.None);
        var firstConnection = CreateConnection(DateTimeOffset.UtcNow.AddHours(1));
        await store.ReplaceAsync(firstConnection, initial, lease, CancellationToken.None);

        await Assert.ThrowsAsync<SonosConnectionConcurrencyException>(() =>
            store.ReplaceAsync(
                CreateConnection(DateTimeOffset.UtcNow.AddHours(2)),
                initial,
                lease,
                CancellationToken.None));

        await lease.DisposeAsync();
        var secondLease = await store.AcquireLeaseAsync(CancellationToken.None);
        var current = await store.ReadSnapshotAsync(secondLease, CancellationToken.None);
        await secondLease.DisposeAsync();

        await Assert.ThrowsAsync<SonosConnectionLeaseLostException>(() =>
            store.ReplaceAsync(
                CreateConnection(DateTimeOffset.UtcNow.AddHours(3)),
                current,
                secondLease,
                CancellationToken.None));
        Assert.Equal(firstConnection, await store.GetCurrentAsync(CancellationToken.None));
    }

    private static OfficeSonosConnection CreateConnection(DateTimeOffset accessTokenExpiresAt) =>
        new(
            "office-household",
            new SonosTokenSet(
                "old-access-token",
                "old-refresh-token",
                accessTokenExpiresAt,
                "playback-control-all"),
            DateTimeOffset.UtcNow);

    private static SonosTokenSet CreateTokenSet(DateTimeOffset expiresAt, string refreshToken) =>
        new("refreshed-access-token", refreshToken, expiresAt, "playback-control-all");

    private sealed class FakeSonosAuthorizationClient(
        Func<SonosTokenSet, CancellationToken, Task<SonosTokenSet>> refresh) : ISonosAuthorizationClient
    {
        private int _refreshCalls;

        public int RefreshCalls => Volatile.Read(ref _refreshCalls);

        public string CreateAuthorizationUri(string state) => throw new NotSupportedException();

        public Task<SonosTokenSet> ExchangeAuthorizationCodeAsync(
            string code,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SonosTokenSet> RefreshAccessTokenAsync(
            SonosTokenSet currentTokens,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _refreshCalls);
            return refresh(currentTokens, cancellationToken);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
