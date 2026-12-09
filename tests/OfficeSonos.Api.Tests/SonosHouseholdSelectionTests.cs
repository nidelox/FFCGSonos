using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OfficeSonos.Api.Authorization;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Tests;

public sealed class SonosHouseholdSelectionTests
{
    [Fact]
    public async Task SingleHouseholdReplacesConnectionAfterDiscovery()
    {
        var connectionStore = new InMemoryOfficeSonosConnectionStore();
        await SeedExistingConnectionAsync(connectionStore);
        var householdClient = new FakeSonosHouseholdClient(["new-household"]);
        using var factory = CreateFactory(householdClient, connectionStore);
        using var client = CreateAdminClient(factory);
        var cookie = await CompleteAuthorizationAsync(client);

        var response = await SendWithCookieAsync(client, HttpMethod.Get, "/api/sonos/authorization/households", cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("connected", await ReadStatusAsync(response));
        var connection = await connectionStore.GetCurrentAsync(CancellationToken.None);
        Assert.Equal("new-household", connection!.HouseholdId);
        Assert.Equal("new-access-token", connection.Tokens.AccessToken);
        Assert.False(factory.Services.GetRequiredService<IStagedSonosAuthorizationStore>()
            .TryGet(ReadCookieValue(cookie), DateTimeOffset.UtcNow, out _));
    }

    [Fact]
    public async Task MultipleHouseholdsRequireValidSelectionBeforeReplacingConnection()
    {
        var connectionStore = new InMemoryOfficeSonosConnectionStore();
        await SeedExistingConnectionAsync(connectionStore);
        var householdClient = new FakeSonosHouseholdClient(["household-one", "household-two"]);
        using var factory = CreateFactory(householdClient, connectionStore);
        using var client = CreateAdminClient(factory);
        var cookie = await CompleteAuthorizationAsync(client);

        var discoveryResponse = await SendWithCookieAsync(
            client,
            HttpMethod.Get,
            "/api/sonos/authorization/households",
            cookie);
        Assert.Equal(HttpStatusCode.OK, discoveryResponse.StatusCode);
        Assert.Equal("selectionRequired", await ReadStatusAsync(discoveryResponse));
        Assert.Equal("existing-household", (await connectionStore.GetCurrentAsync(CancellationToken.None))!.HouseholdId);

        var invalidSelection = await PostHouseholdSelectionAsync(client, cookie, "not-returned");
        Assert.Equal(HttpStatusCode.BadRequest, invalidSelection.StatusCode);
        Assert.Equal("existing-household", (await connectionStore.GetCurrentAsync(CancellationToken.None))!.HouseholdId);

        var selection = await PostHouseholdSelectionAsync(client, cookie, "household-two");
        Assert.Equal(HttpStatusCode.OK, selection.StatusCode);
        Assert.Equal("household-two", (await connectionStore.GetCurrentAsync(CancellationToken.None))!.HouseholdId);
        Assert.False(factory.Services.GetRequiredService<IStagedSonosAuthorizationStore>()
            .TryGet(ReadCookieValue(cookie), DateTimeOffset.UtcNow, out _));
    }

    [Fact]
    public async Task DiscoveryFailureKeepsExistingConnectionAndPendingAuthorization()
    {
        var connectionStore = new InMemoryOfficeSonosConnectionStore();
        await SeedExistingConnectionAsync(connectionStore);
        var householdClient = new FakeSonosHouseholdClient(failure: new HttpRequestException("Sonos unavailable"));
        using var factory = CreateFactory(householdClient, connectionStore);
        using var client = CreateAdminClient(factory);
        var cookie = await CompleteAuthorizationAsync(client);

        var response = await SendWithCookieAsync(client, HttpMethod.Get, "/api/sonos/authorization/households", cookie);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("existing-household", (await connectionStore.GetCurrentAsync(CancellationToken.None))!.HouseholdId);
        Assert.True(factory.Services.GetRequiredService<IStagedSonosAuthorizationStore>()
            .TryGet(ReadCookieValue(cookie), DateTimeOffset.UtcNow, out _));
    }

    [Fact]
    public async Task EmptyHouseholdListKeepsExistingConnection()
    {
        var connectionStore = new InMemoryOfficeSonosConnectionStore();
        await SeedExistingConnectionAsync(connectionStore);
        using var factory = CreateFactory(new FakeSonosHouseholdClient([]), connectionStore);
        using var client = CreateAdminClient(factory);
        var cookie = await CompleteAuthorizationAsync(client);

        var response = await SendWithCookieAsync(client, HttpMethod.Get, "/api/sonos/authorization/households", cookie);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("existing-household", (await connectionStore.GetCurrentAsync(CancellationToken.None))!.HouseholdId);
    }

    [Fact]
    public async Task CancellingPendingSelectionKeepsExistingConnection()
    {
        var connectionStore = new InMemoryOfficeSonosConnectionStore();
        await SeedExistingConnectionAsync(connectionStore);
        using var factory = CreateFactory(new FakeSonosHouseholdClient(["household-one", "household-two"]), connectionStore);
        using var client = CreateAdminClient(factory);
        var cookie = await CompleteAuthorizationAsync(client);

        var response = await SendWithCookieAsync(client, HttpMethod.Delete, "/api/sonos/authorization/pending", cookie);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("existing-household", (await connectionStore.GetCurrentAsync(CancellationToken.None))!.HouseholdId);
        Assert.False(factory.Services.GetRequiredService<IStagedSonosAuthorizationStore>()
            .TryGet(ReadCookieValue(cookie), DateTimeOffset.UtcNow, out _));
    }

    [Fact]
    public async Task SonosAuthorizationCancellationKeepsExistingConnection()
    {
        var connectionStore = new InMemoryOfficeSonosConnectionStore();
        await SeedExistingConnectionAsync(connectionStore);
        using var factory = CreateFactory(new FakeSonosHouseholdClient(["new-household"]), connectionStore);
        using var client = CreateAdminClient(factory);
        var (state, cookie) = await StartAuthorizationAsync(client);

        var callback = new HttpRequestMessage(
            HttpMethod.Get,
            QueryHelpers.AddQueryString("/api/sonos/callback", new Dictionary<string, string?>
            {
                ["state"] = state,
                ["error"] = "access_denied",
            }));
        callback.Headers.Add("Cookie", cookie);
        var response = await client.SendAsync(callback);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("existing-household", (await connectionStore.GetCurrentAsync(CancellationToken.None))!.HouseholdId);
    }

    [Fact]
    public async Task SonosConnectionManagementRequiresAdministratorRole()
    {
        using var factory = CreateFactory(
            new FakeSonosHouseholdClient(["household-one"]),
            new InMemoryOfficeSonosConnectionStore());
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", EntraApiFactory.CreateToken(role: "Sonos.Controller"));

        var startResponse = await client.PostAsync("/api/sonos/authorization/start", content: null);
        var discoveryResponse = await client.GetAsync("/api/sonos/authorization/households");
        var selectionResponse = await client.PostAsJsonAsync(
            "/api/sonos/authorization/households",
            new { householdId = "household-one" });
        var cancelResponse = await client.DeleteAsync("/api/sonos/authorization/pending");

        Assert.Equal(HttpStatusCode.Forbidden, startResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, discoveryResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, selectionResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, cancelResponse.StatusCode);
    }

    [Fact]
    public async Task SonosHouseholdClientUsesAuthorizedHouseholdsEndpoint()
    {
        string? capturedAuthorization = null;
        Uri? capturedUri = null;
        var handler = new CallbackHttpMessageHandler((request, _) =>
        {
            capturedAuthorization = request.Headers.Authorization?.ToString();
            capturedUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"households":[{"id":"household-one"},{"id":"household-two"}]}"""),
            });
        });
        using var client = new HttpClient(handler);
        var householdClient = new SonosHouseholdClient(client);

        var households = await householdClient.GetHouseholdsAsync("sonos-access-token", CancellationToken.None);

        Assert.Equal("https://api.ws.sonos.com/control/api/v1/households", capturedUri!.ToString());
        Assert.Equal("Bearer sonos-access-token", capturedAuthorization);
        Assert.Equal(new[] { "household-one", "household-two" }, households.Select(household => household.Id));
    }

    private static EntraApiFactory CreateFactory(
        FakeSonosHouseholdClient householdClient,
        InMemoryOfficeSonosConnectionStore connectionStore) =>
        new()
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<ISonosAuthorizationStateStore>();
                services.AddSingleton<ISonosAuthorizationStateStore, InMemoryAuthorizationStateStore>();
                services.RemoveAll<ISonosAuthorizationClient>();
                services.AddSingleton<ISonosAuthorizationClient, FakeSonosAuthorizationClient>();
                services.RemoveAll<ISonosHouseholdClient>();
                services.AddSingleton<ISonosHouseholdClient>(householdClient);
                services.RemoveAll<IOfficeSonosConnectionStore>();
                services.AddSingleton<IOfficeSonosConnectionStore>(connectionStore);
            },
        };

    private static HttpClient CreateAdminClient(EntraApiFactory factory)
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", EntraApiFactory.CreateToken(role: "Sonos.Administrator"));
        return client;
    }

    private static async Task<string> CompleteAuthorizationAsync(HttpClient client)
    {
        var (state, cookie) = await StartAuthorizationAsync(client);

        var callback = new HttpRequestMessage(
            HttpMethod.Get,
            QueryHelpers.AddQueryString("/api/sonos/callback", new Dictionary<string, string?>
            {
                ["state"] = state,
                ["code"] = "authorization-code",
            }));
        callback.Headers.Add("Cookie", cookie);
        var callbackResponse = await client.SendAsync(callback);

        Assert.Equal(HttpStatusCode.Redirect, callbackResponse.StatusCode);
        return cookie;
    }

    private static async Task<(string State, string Cookie)> StartAuthorizationAsync(HttpClient client)
    {
        var startResponse = await client.PostAsync("/api/sonos/authorization/start", content: null);
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);
        var body = await startResponse.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        var authorizationUrl = json.RootElement.GetProperty("authorizationUrl").GetString();
        var state = QueryHelpers.ParseQuery(new Uri(authorizationUrl!).Query)["state"].ToString();
        var cookieHeader = Assert.Single(startResponse.Headers.GetValues("Set-Cookie"));
        var cookie = cookieHeader.Split(';')[0];

        return (state, cookie);
    }

    private static async Task<HttpResponseMessage> SendWithCookieAsync(
        HttpClient client,
        HttpMethod method,
        string uri,
        string cookie)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PostHouseholdSelectionAsync(
        HttpClient client,
        string cookie,
        string householdId)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/sonos/authorization/households")
        {
            Content = JsonContent.Create(new { householdId }),
        };
        request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request);
    }

    private static async Task<string?> ReadStatusAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("status").GetString();
    }

    private static string ReadCookieValue(string cookie) => cookie.Split('=', 2)[1];

    private static Task SeedExistingConnectionAsync(IOfficeSonosConnectionStore store) =>
        store.ReplaceAsync(
            new OfficeSonosConnection(
                "existing-household",
                new SonosTokenSet(
                    "existing-access-token",
                    "existing-refresh-token",
                    DateTimeOffset.UtcNow.AddHours(1),
                    "playback-control-all"),
                DateTimeOffset.UtcNow),
            CancellationToken.None);

    private sealed class FakeSonosHouseholdClient(
        IReadOnlyList<string>? householdIds = null,
        Exception? failure = null) : ISonosHouseholdClient
    {
        public Task<IReadOnlyList<SonosHousehold>> GetHouseholdsAsync(
            string accessToken,
            CancellationToken cancellationToken)
        {
            if (failure is not null)
            {
                throw failure;
            }

            IReadOnlyList<SonosHousehold> households =
                (householdIds ?? []).Select(id => new SonosHousehold(id)).ToArray();
            return Task.FromResult(households);
        }
    }

    private sealed class FakeSonosAuthorizationClient : ISonosAuthorizationClient
    {
        public string CreateAuthorizationUri(string state) =>
            QueryHelpers.AddQueryString("https://sonos.example/authorize", "state", state);

        public Task<SonosTokenSet> ExchangeAuthorizationCodeAsync(
            string code,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SonosTokenSet(
                "new-access-token",
                "new-refresh-token",
                DateTimeOffset.UtcNow.AddHours(1),
                "playback-control-all"));

        public Task<SonosTokenSet> RefreshAccessTokenAsync(
            SonosTokenSet currentTokens,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("Token refresh is not used by this test client.");
    }

    private sealed class InMemoryAuthorizationStateStore : ISonosAuthorizationStateStore
    {
        private readonly ConcurrentDictionary<string, Transaction> _transactions = new();

        public Task CreateAsync(
            string state,
            string browserBinding,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken)
        {
            _transactions[state] = new Transaction(Hash(browserBinding), expiresAt);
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

    private sealed class CallbackHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => callback(request, cancellationToken);
    }
}
