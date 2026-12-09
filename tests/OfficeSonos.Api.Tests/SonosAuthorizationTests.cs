using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OfficeSonos.Api.Authorization;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Tests;

public sealed class SonosAuthorizationTests
{
    [Fact]
    public async Task AuthorizationInitiationRequiresAdministratorRole()
    {
        using var factory = CreateFactory(new InMemoryAuthorizationStateStore(), new FakeSonosAuthorizationClient());
        using var client = CreateClient(factory, "Sonos.Controller");

        var response = await client.PostAsync("/api/sonos/authorization/start", content: null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CallbackSurvivesApiRestartAndRejectsReplay()
    {
        var store = new InMemoryAuthorizationStateStore();
        var sonosClient = new FakeSonosAuthorizationClient();
        string state;
        string cookie;

        using (var firstFactory = CreateFactory(store, sonosClient))
        using (var firstClient = CreateClient(firstFactory, "Sonos.Administrator"))
        {
            (state, cookie) = await StartAuthorizationAsync(firstClient);
        }

        using var restartedFactory = CreateFactory(store, sonosClient);
        using var restartedClient = CreateClient(restartedFactory, "Sonos.Administrator");

        var callback = await CallbackAsync(restartedClient, state, cookie, "auth-code");
        var replay = await CallbackAsync(restartedClient, state, cookie, "auth-code");

        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("complete", GetAuthorizationResult(callback));
        Assert.Equal("invalid", GetAuthorizationResult(replay));
        Assert.Equal(new[] { "auth-code" }, sonosClient.ExchangedCodes);
        Assert.DoesNotContain("server-access-token", callback.Headers.Location!.OriginalString);
        var browserBinding = cookie.Split('=', 2)[1];
        var stagedStore = restartedFactory.Services.GetRequiredService<IStagedSonosAuthorizationStore>();
        Assert.True(stagedStore.TryGet(browserBinding, DateTimeOffset.UtcNow, out var stagedToken));
        Assert.Equal("server-access-token", stagedToken!.AccessToken);
    }

    [Fact]
    public async Task ConcurrentCallbacksConsumeStateOnlyOnce()
    {
        var sonosClient = new FakeSonosAuthorizationClient();
        using var factory = CreateFactory(new InMemoryAuthorizationStateStore(), sonosClient);
        using var client = CreateClient(factory, "Sonos.Administrator");
        var (state, cookie) = await StartAuthorizationAsync(client);

        var responses = await Task.WhenAll(
            CallbackAsync(client, state, cookie, "auth-code"),
            CallbackAsync(client, state, cookie, "auth-code"));

        Assert.Equal(1, responses.Count(response => GetAuthorizationResult(response) == "complete"));
        Assert.Equal(1, responses.Count(response => GetAuthorizationResult(response) == "invalid"));
        Assert.Single(sonosClient.ExchangedCodes);
    }

    [Fact]
    public async Task CallbackReportsCancellationWithoutExchangingCode()
    {
        var sonosClient = new FakeSonosAuthorizationClient();
        using var factory = CreateFactory(new InMemoryAuthorizationStateStore(), sonosClient);
        using var client = CreateClient(factory, "Sonos.Administrator");
        var (state, cookie) = await StartAuthorizationAsync(client);

        var response = await CallbackAsync(client, state, cookie, code: null, error: "access_denied");

        Assert.Equal("cancelled", GetAuthorizationResult(response));
        Assert.Empty(sonosClient.ExchangedCodes);
    }

    [Fact]
    public async Task ExpiredCallbackCannotExchangeCode()
    {
        var clock = new TestTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var sonosClient = new FakeSonosAuthorizationClient();
        using var factory = CreateFactory(new InMemoryAuthorizationStateStore(), sonosClient, clock);
        using var client = CreateClient(factory, "Sonos.Administrator");
        var (state, cookie) = await StartAuthorizationAsync(client);
        clock.Advance(TimeSpan.FromMinutes(11));

        var response = await CallbackAsync(client, state, cookie, "auth-code");

        Assert.Equal("expired", GetAuthorizationResult(response));
        Assert.Empty(sonosClient.ExchangedCodes);
    }

    [Fact]
    public async Task BrowserMismatchDoesNotConsumeValidCallbackState()
    {
        var sonosClient = new FakeSonosAuthorizationClient();
        using var factory = CreateFactory(new InMemoryAuthorizationStateStore(), sonosClient);
        using var client = CreateClient(factory, "Sonos.Administrator");
        var (state, cookie) = await StartAuthorizationAsync(client);

        var mismatched = await CallbackAsync(client, state, "__Host-office-sonos-auth=wrong-value", "auth-code");
        var valid = await CallbackAsync(client, state, cookie, "auth-code");

        Assert.Equal("invalid", GetAuthorizationResult(mismatched));
        Assert.Equal("complete", GetAuthorizationResult(valid));
        Assert.Equal(new[] { "auth-code" }, sonosClient.ExchangedCodes);
    }

    [Fact]
    public async Task SonosAuthorizationClientExchangesCodeServerSide()
    {
        string? capturedAuthorization = null;
        string? capturedBody = null;
        Uri? capturedUri = null;
        var handler = new CallbackHttpMessageHandler(async (request, cancellationToken) =>
        {
            capturedAuthorization = request.Headers.Authorization?.Parameter;
            capturedUri = request.RequestUri;
            capturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"access_token":"access","refresh_token":"refresh","expires_in":3600,"scope":"playback-control-all","token_type":"Bearer"}"""),
            };
        });
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sonos:ClientId"] = "integration-id",
                ["Sonos:ClientSecret"] = "integration-secret",
                ["Sonos:RedirectUri"] = "https://office.example.com/api/sonos/callback",
            })
            .Build();
        using var httpClient = new HttpClient(handler);
        var client = new SonosAuthorizationClient(
            httpClient,
            configuration,
            new ConfigurationSonosClientSecretProvider(configuration));

        var authorizationUrl = client.CreateAuthorizationUri("opaque-state");
        var tokenSet = await client.ExchangeAuthorizationCodeAsync("authorization-code", CancellationToken.None);

        var authorizationQuery = QueryHelpers.ParseQuery(new Uri(authorizationUrl).Query);
        Assert.Equal(
            "https://api.sonos.com/login/v3/oauth",
            new Uri(authorizationUrl).GetLeftPart(UriPartial.Path));
        Assert.Equal("opaque-state", authorizationQuery["state"]);
        Assert.Equal("integration-id", authorizationQuery["client_id"]);
        Assert.Equal("code", authorizationQuery["response_type"]);
        Assert.Equal("playback-control-all", authorizationQuery["scope"]);
        Assert.Equal("https://api.sonos.com/login/v3/oauth/access", capturedUri!.ToString());
        Assert.Equal(
            Convert.ToBase64String(Encoding.UTF8.GetBytes("integration-id:integration-secret")),
            capturedAuthorization);
        var form = QueryHelpers.ParseQuery($"?{capturedBody}");
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal("authorization-code", form["code"]);
        Assert.Equal("https://office.example.com/api/sonos/callback", form["redirect_uri"]);
        Assert.Equal("access", tokenSet.AccessToken);
        Assert.Equal("refresh", tokenSet.RefreshToken);
        Assert.True(tokenSet.AccessTokenExpiresAt > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task SonosAuthorizationClientRefreshesTokenAndKeepsRefreshTokenWhenNotRotated()
    {
        string? capturedAuthorization = null;
        string? capturedBody = null;
        var handler = new CallbackHttpMessageHandler(async (request, cancellationToken) =>
        {
            capturedAuthorization = request.Headers.Authorization?.Parameter;
            capturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"access_token":"refreshed-access","expires_in":3600,"token_type":"Bearer"}"""),
            };
        });
        var configuration = CreateSonosClientConfiguration();
        using var httpClient = new HttpClient(handler);
        var client = new SonosAuthorizationClient(
            httpClient,
            configuration,
            new ConfigurationSonosClientSecretProvider(configuration));

        var tokenSet = await client.RefreshAccessTokenAsync(
            new SonosTokenSet(
                "expired-access-token",
                "existing-refresh-token",
                DateTimeOffset.UtcNow.AddSeconds(-1),
                "custom-scope"),
            CancellationToken.None);

        Assert.Equal(
            Convert.ToBase64String(Encoding.UTF8.GetBytes("integration-id:integration-secret")),
            capturedAuthorization);
        var form = QueryHelpers.ParseQuery($"?{capturedBody}");
        Assert.Equal("refresh_token", form["grant_type"]);
        Assert.Equal("existing-refresh-token", form["refresh_token"]);
        Assert.Equal("refreshed-access", tokenSet.AccessToken);
        Assert.Equal("existing-refresh-token", tokenSet.RefreshToken);
        Assert.Equal("custom-scope", tokenSet.Scope);
    }

    [Fact]
    public async Task SonosAuthorizationClientReportsRevokedRefreshToken()
    {
        var handler = new CallbackHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":"invalid_grant"}"""),
            }));
        var configuration = CreateSonosClientConfiguration();
        using var httpClient = new HttpClient(handler);
        var client = new SonosAuthorizationClient(
            httpClient,
            configuration,
            new ConfigurationSonosClientSecretProvider(configuration));

        await Assert.ThrowsAsync<SonosAuthorizationRevokedException>(() =>
            client.RefreshAccessTokenAsync(
                new SonosTokenSet(
                    "expired",
                    "revoked-refresh-token",
                    DateTimeOffset.UtcNow.AddSeconds(-1),
                    "playback-control-all"),
                CancellationToken.None));
    }

    [Fact]
    public async Task SonosAuthorizationClientPreservesTransientRefreshErrors()
    {
        var handler = new CallbackHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var configuration = CreateSonosClientConfiguration();
        using var httpClient = new HttpClient(handler);
        var client = new SonosAuthorizationClient(
            httpClient,
            configuration,
            new ConfigurationSonosClientSecretProvider(configuration));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.RefreshAccessTokenAsync(
                new SonosTokenSet(
                    "expired",
                    "refresh-token",
                    DateTimeOffset.UtcNow.AddSeconds(-1),
                    "playback-control-all"),
                CancellationToken.None));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
    }

    private static EntraApiFactory CreateFactory(
        InMemoryAuthorizationStateStore stateStore,
        FakeSonosAuthorizationClient sonosClient,
        TimeProvider? timeProvider = null)
    {
        return new EntraApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<ISonosAuthorizationStateStore>();
                services.AddSingleton<ISonosAuthorizationStateStore>(stateStore);
                services.RemoveAll<ISonosAuthorizationClient>();
                services.AddSingleton<ISonosAuthorizationClient>(sonosClient);
                if (timeProvider is not null)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(timeProvider);
                }
            },
        };
    }

    private static HttpClient CreateClient(EntraApiFactory factory, string? role)
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        if (role is not null)
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", EntraApiFactory.CreateToken(role: role));
        }

        return client;
    }

    private static async Task<(string State, string Cookie)> StartAuthorizationAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/sonos/authorization/start", content: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var responseBody = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(responseBody);
        var authorizationUrl = json.RootElement.GetProperty("authorizationUrl").GetString();
        Assert.NotNull(authorizationUrl);
        var authorizationQuery = QueryHelpers.ParseQuery(new Uri(authorizationUrl).Query);
        Assert.Equal("https://sonos.example/authorize", new Uri(authorizationUrl).GetLeftPart(UriPartial.Path));
        var state = authorizationQuery["state"].ToString();
        Assert.False(string.IsNullOrWhiteSpace(state));

        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("HttpOnly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Secure", setCookie, StringComparison.OrdinalIgnoreCase);
        return (state, setCookie.Split(';')[0]);
    }

    private static async Task<HttpResponseMessage> CallbackAsync(
        HttpClient client,
        string state,
        string cookie,
        string? code,
        string? error = null)
    {
        var query = new Dictionary<string, string?> { ["state"] = state, ["code"] = code, ["error"] = error };
        var request = new HttpRequestMessage(HttpMethod.Get, QueryHelpers.AddQueryString("/api/sonos/callback", query));
        request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request);
    }

    private static string? GetAuthorizationResult(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        var location = response.Headers.Location;
        var queryStart = location.OriginalString.IndexOf('?');
        var query = queryStart >= 0 ? location.OriginalString[queryStart..] : string.Empty;
        return QueryHelpers.ParseQuery(query)["sonosAuthorization"].ToString();
    }

    private static IConfiguration CreateSonosClientConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sonos:ClientId"] = "integration-id",
                ["Sonos:ClientSecret"] = "integration-secret",
                ["Sonos:RedirectUri"] = "https://office.example.com/api/sonos/callback",
            })
            .Build();

    private sealed class InMemoryAuthorizationStateStore : ISonosAuthorizationStateStore
    {
        private readonly ConcurrentDictionary<string, Transaction> _transactions = new();

        public Task CreateAsync(
            string state,
            string browserBinding,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken)
        {
            var transaction = new Transaction(Hash(browserBinding), expiresAt);
            if (!_transactions.TryAdd(state, transaction))
            {
                throw new InvalidOperationException("Duplicate state in test store.");
            }

            return Task.CompletedTask;
        }

        public Task<SonosAuthorizationStateResult> ConsumeAsync(
            string state,
            string browserBinding,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            if (!_transactions.TryGetValue(state, out var transaction))
            {
                return Task.FromResult(SonosAuthorizationStateResult.NotFoundOrAlreadyConsumed);
            }

            if (!CryptographicOperations.FixedTimeEquals(Hash(browserBinding), transaction.BrowserBindingHash))
            {
                return Task.FromResult(SonosAuthorizationStateResult.BrowserMismatch);
            }

            if (!_transactions.TryRemove(state, out _))
            {
                return Task.FromResult(SonosAuthorizationStateResult.NotFoundOrAlreadyConsumed);
            }

            return Task.FromResult(transaction.ExpiresAt <= now
                ? SonosAuthorizationStateResult.Expired
                : SonosAuthorizationStateResult.Consumed);
        }

        private static byte[] Hash(string value) =>
            SHA256.HashData(Encoding.UTF8.GetBytes(value));

        private sealed record Transaction(byte[] BrowserBindingHash, DateTimeOffset ExpiresAt);
    }

    private sealed class FakeSonosAuthorizationClient : ISonosAuthorizationClient
    {
        private readonly ConcurrentQueue<string> _exchangedCodes = new();

        public IReadOnlyCollection<string> ExchangedCodes => _exchangedCodes.ToArray();

        public string CreateAuthorizationUri(string state) =>
            QueryHelpers.AddQueryString("https://sonos.example/authorize", "state", state);

        public Task<SonosTokenSet> ExchangeAuthorizationCodeAsync(
            string code,
            CancellationToken cancellationToken)
        {
            _exchangedCodes.Enqueue(code);
            return Task.FromResult(new SonosTokenSet(
                "server-access-token",
                "server-refresh-token",
                DateTimeOffset.UtcNow.AddHours(1),
                "playback-control-all"));
        }

        public Task<SonosTokenSet> RefreshAccessTokenAsync(
            SonosTokenSet currentTokens,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("Token refresh is not used by this test client.");
    }

    private sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now = _now.Add(by);
    }

    private sealed class CallbackHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => callback(request, cancellationToken);
    }
}
