namespace OfficeSonos.Api.Authorization;

public interface ISonosAuthorizationStateStore
{
    Task CreateAsync(
        string state,
        string browserBinding,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken);

    Task<SonosAuthorizationStateResult> ConsumeAsync(
        string state,
        string browserBinding,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}

public enum SonosAuthorizationStateResult
{
    Consumed,
    Expired,
    BrowserMismatch,
    NotFoundOrAlreadyConsumed,
}

public sealed class SonosAuthorizationStateStoreUnavailableException(string message) : Exception(message);
