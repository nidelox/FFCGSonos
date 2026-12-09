using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace OfficeSonos.Api.Sonos;

public interface IStagedSonosAuthorizationStore
{
    void Store(string browserBinding, SonosTokenSet tokenSet, DateTimeOffset expiresAt);
    bool TryGet(string browserBinding, DateTimeOffset now, out SonosTokenSet? tokenSet);
    void Remove(string browserBinding);
}

public sealed class InMemoryStagedSonosAuthorizationStore : IStagedSonosAuthorizationStore
{
    private readonly ConcurrentDictionary<string, StagedAuthorization> _authorizations = new();

    public void Store(string browserBinding, SonosTokenSet tokenSet, DateTimeOffset expiresAt)
    {
        RemoveExpired(now: DateTimeOffset.UtcNow);
        var browserBindingHash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(browserBinding)));
        _authorizations[browserBindingHash] = new StagedAuthorization(tokenSet, expiresAt);
    }

    public bool TryGet(string browserBinding, DateTimeOffset now, out SonosTokenSet? tokenSet)
    {
        var browserBindingHash = Hash(browserBinding);
        if (!_authorizations.TryGetValue(browserBindingHash, out var authorization))
        {
            tokenSet = null;
            return false;
        }

        if (authorization.ExpiresAt <= now)
        {
            _authorizations.TryRemove(browserBindingHash, out _);
            tokenSet = null;
            return false;
        }

        tokenSet = authorization.TokenSet;
        return true;
    }

    public void Remove(string browserBinding) =>
        _authorizations.TryRemove(Hash(browserBinding), out _);

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var (key, authorization) in _authorizations)
        {
            if (authorization.ExpiresAt <= now)
            {
                _authorizations.TryRemove(key, out _);
            }
        }
    }

    private static string Hash(string browserBinding) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(browserBinding)));

    private sealed record StagedAuthorization(SonosTokenSet TokenSet, DateTimeOffset ExpiresAt);
}
