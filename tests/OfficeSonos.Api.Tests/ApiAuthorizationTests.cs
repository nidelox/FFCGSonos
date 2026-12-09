using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OfficeSonos.Api.Hosting;

namespace OfficeSonos.Api.Tests;

public sealed class ApiAuthorizationTests : IClassFixture<EntraApiFactory>
{
    private readonly HttpClient _client;

    public ApiAuthorizationTests(EntraApiFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
    }

    [Fact]
    public async Task MissingTokenIsRejected()
    {
        var response = await _client.GetAsync("/api/access/controller");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task HealthEndpointDoesNotRequireSignIn()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("Production", HttpStatusCode.OK)]
    [InlineData("Development", HttpStatusCode.TemporaryRedirect)]
    public async Task HttpsRedirectionIsOnlyEnabledInDevelopment(
        string environmentName,
        HttpStatusCode expectedStatus)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environmentName,
        });
        builder.WebHost.UseTestServer();
        builder.Services.Configure<HttpsRedirectionOptions>(options => options.HttpsPort = 443);
        await using var app = builder.Build();
        app.UseHttpsRedirectionInDevelopment();
        app.MapGet("/health", () => Results.Ok());
        await app.StartAsync();
        using var client = app.GetTestClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(expectedStatus, response.StatusCode);
        if (environmentName == Environments.Production)
        {
            Assert.Null(response.Headers.Location);
        }
        else
        {
            Assert.Equal("https", response.Headers.Location?.Scheme);
        }
    }

    [Fact]
    public async Task InvalidTokenIsRejected()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/access/controller");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-jwt");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task WrongAudienceTokenIsRejected()
    {
        using var request = CreateRequest(
            "/api/access/controller",
            EntraApiFactory.CreateToken(audience: "api://another-api", role: "Sonos.Controller"));

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TokenWithoutRequiredScopeIsRejected()
    {
        using var request = CreateRequest(
            "/api/access/controller",
            EntraApiFactory.CreateToken(role: "Sonos.Controller", scope: null));

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ControllerAndAdministratorRolesAreEnforcedSeparately()
    {
        using var controllerRequest = CreateRequest(
            "/api/access/controller",
            EntraApiFactory.CreateToken(role: "Sonos.Controller"));
        using var controllerAdminRequest = CreateRequest(
            "/api/access/administrator",
            EntraApiFactory.CreateToken(role: "Sonos.Controller"));
        using var administratorRequest = CreateRequest(
            "/api/access/administrator",
            EntraApiFactory.CreateToken(role: "Sonos.Administrator"));
        using var administratorControllerRequest = CreateRequest(
            "/api/access/controller",
            EntraApiFactory.CreateToken(role: "Sonos.Administrator"));

        var controllerResponse = await _client.SendAsync(controllerRequest);
        var controllerAdminResponse = await _client.SendAsync(controllerAdminRequest);
        var administratorResponse = await _client.SendAsync(administratorRequest);
        var administratorControllerResponse = await _client.SendAsync(administratorControllerRequest);

        Assert.Equal(HttpStatusCode.OK, controllerResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, controllerAdminResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, administratorResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, administratorControllerResponse.StatusCode);
    }

    private static HttpRequestMessage CreateRequest(string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }
}
