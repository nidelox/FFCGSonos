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
