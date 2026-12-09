using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OfficeSonos.Api.Controllers;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Tests;

public sealed class SonosConnectionStatusTests
{
    [Fact]
    public async Task ControllerAndAdministratorCanReadStatusButOtherUsersCannot()
    {
        using var factory = CreateFactory(new FakeSonosConnectionManager(CreateConnection()));
        using var controllerClient = CreateClient(factory, "Sonos.Controller");
        using var administratorClient = CreateClient(factory, "Sonos.Administrator");
        using var unassignedClient = CreateClient(factory, role: null);

        var response = await controllerClient.GetAsync("/api/sonos/connection");
        var status = await response.Content.ReadFromJsonAsync<SonosConnectionStatusResponse>();
        var administratorResponse = await administratorClient.GetAsync("/api/sonos/connection");
        var unassignedResponse = await unassignedClient.GetAsync("/api/sonos/connection");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("connected", status!.Status);
        Assert.Equal("office-household", status.HouseholdId);
        Assert.Equal(HttpStatusCode.OK, administratorResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unassignedResponse.StatusCode);
    }

    [Fact]
    public async Task MissingConnectionReportsThatSetupIsRequired()
    {
        using var factory = CreateFactory(new FakeSonosConnectionManager(null));
        using var client = CreateClient(factory, "Sonos.Controller");

        var response = await client.GetAsync("/api/sonos/connection");
        var status = await response.Content.ReadFromJsonAsync<SonosConnectionStatusResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("notConnected", status!.Status);
        Assert.Null(status.HouseholdId);
    }

    [Fact]
    public async Task RevokedAuthorizationAndTransientOutageHaveExplicitStatuses()
    {
        using var revokedFactory = CreateFactory(new FakeSonosConnectionManager(
            failure: new SonosConnectionRequiresAuthorizationException("Reauthorization required.")));
        using var revokedClient = CreateClient(revokedFactory, "Sonos.Controller");
        using var unavailableFactory = CreateFactory(new FakeSonosConnectionManager(
            failure: new HttpRequestException("Sonos unavailable.")));
        using var unavailableClient = CreateClient(unavailableFactory, "Sonos.Controller");

        var revoked = await revokedClient.GetFromJsonAsync<SonosConnectionStatusResponse>("/api/sonos/connection");
        var unavailable = await unavailableClient.GetFromJsonAsync<SonosConnectionStatusResponse>("/api/sonos/connection");

        Assert.Equal("reauthorizationRequired", revoked!.Status);
        Assert.Equal("temporarilyUnavailable", unavailable!.Status);
    }

    private static EntraApiFactory CreateFactory(ISonosConnectionManager connectionManager) =>
        new()
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<ISonosConnectionManager>();
                services.AddSingleton(connectionManager);
            },
        };

    private static HttpClient CreateClient(EntraApiFactory factory, string? role)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", EntraApiFactory.CreateToken(role: role));
        return client;
    }

    private static OfficeSonosConnection CreateConnection() =>
        new(
            "office-household",
            new SonosTokenSet(
                "access-token",
                "refresh-token",
                DateTimeOffset.UtcNow.AddHours(1),
                "playback-control-all"),
            DateTimeOffset.UtcNow);

    private sealed class FakeSonosConnectionManager(
        OfficeSonosConnection? connection = null,
        Exception? failure = null) : ISonosConnectionManager
    {
        public Task<OfficeSonosConnection?> GetUsableConnectionAsync(CancellationToken cancellationToken) =>
            failure is null ? Task.FromResult(connection) : Task.FromException<OfficeSonosConnection?>(failure);
    }
}
