using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;

namespace OfficeSonos.Api.Sonos;

public interface ISonosAuthorizationClient
{
    string CreateAuthorizationUri(string state);
    Task<SonosTokenSet> ExchangeAuthorizationCodeAsync(string code, CancellationToken cancellationToken);
    Task<SonosTokenSet> RefreshAccessTokenAsync(
        SonosTokenSet currentTokens,
        CancellationToken cancellationToken);
}

public sealed record SonosTokenSet(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset AccessTokenExpiresAt,
    string Scope);

public sealed class SonosAuthorizationNotConfiguredException(string message) : Exception(message);

public sealed class SonosAuthorizationRevokedException(string message) : Exception(message);

public sealed class SonosAuthorizationClient(
    HttpClient httpClient,
    IConfiguration configuration,
    ISonosClientSecretProvider clientSecretProvider)
    : ISonosAuthorizationClient
{
    private const string AuthorizationEndpoint = "https://api.sonos.com/login/v3/oauth";
    private const string TokenEndpoint = "https://api.sonos.com/login/v3/oauth/access";

    public string CreateAuthorizationUri(string state)
    {
        var clientId = RequiredSetting("Sonos:ClientId");
        var redirectUri = RequiredRedirectUri();

        return QueryHelpers.AddQueryString(AuthorizationEndpoint, new Dictionary<string, string?>
        {
            ["client_id"] = clientId,
            ["response_type"] = "code",
            ["scope"] = "playback-control-all",
            ["state"] = state,
            ["redirect_uri"] = redirectUri,
        });
    }

    public async Task<SonosTokenSet> ExchangeAuthorizationCodeAsync(
        string code,
        CancellationToken cancellationToken)
    {
        var clientId = RequiredSetting("Sonos:ClientId");
        var clientSecret = await clientSecretProvider.GetSecretAsync(cancellationToken);
        var redirectUri = RequiredRedirectUri();
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = redirectUri,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}")));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var tokenResponse = await response.Content.ReadFromJsonAsync<TokenResponse>(
            cancellationToken: cancellationToken);
        if (tokenResponse is null
            || string.IsNullOrWhiteSpace(tokenResponse.AccessToken)
            || string.IsNullOrWhiteSpace(tokenResponse.RefreshToken)
            || tokenResponse.ExpiresIn <= 0
            || !string.Equals(tokenResponse.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Sonos returned an invalid authorization token response.");
        }

        return new SonosTokenSet(
            tokenResponse.AccessToken,
            tokenResponse.RefreshToken,
            DateTimeOffset.UtcNow.AddSeconds(tokenResponse.ExpiresIn),
            tokenResponse.Scope ?? "playback-control-all");
    }

    public async Task<SonosTokenSet> RefreshAccessTokenAsync(
        SonosTokenSet currentTokens,
        CancellationToken cancellationToken)
    {
        var clientId = RequiredSetting("Sonos:ClientId");
        var clientSecret = await clientSecretProvider.GetSecretAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = currentTokens.RefreshToken,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}")));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode is System.Net.HttpStatusCode.BadRequest
                or System.Net.HttpStatusCode.Unauthorized)
            {
                var error = await response.Content.ReadFromJsonAsync<TokenError>(
                    cancellationToken: cancellationToken);
                if (string.Equals(error?.Error, "invalid_grant", StringComparison.Ordinal))
                {
                    throw new SonosAuthorizationRevokedException(
                        "Sonos rejected the refresh token. Administrator reauthorization is required.");
                }
            }

            throw new HttpRequestException(
                "Sonos token refresh failed.",
                inner: null,
                response.StatusCode);
        }

        var tokenResponse = await response.Content.ReadFromJsonAsync<TokenResponse>(
            cancellationToken: cancellationToken);
        if (tokenResponse is null
            || string.IsNullOrWhiteSpace(tokenResponse.AccessToken)
            || tokenResponse.ExpiresIn <= 0
            || !string.Equals(tokenResponse.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Sonos returned an invalid refreshed token response.");
        }

        return new SonosTokenSet(
            tokenResponse.AccessToken,
            string.IsNullOrWhiteSpace(tokenResponse.RefreshToken)
                ? currentTokens.RefreshToken
                : tokenResponse.RefreshToken,
            DateTimeOffset.UtcNow.AddSeconds(tokenResponse.ExpiresIn),
            tokenResponse.Scope ?? currentTokens.Scope);
    }

    private string RequiredSetting(string key) =>
        !string.IsNullOrWhiteSpace(configuration[key])
            ? configuration[key]!
            : throw new SonosAuthorizationNotConfiguredException($"Configure {key} before starting Sonos authorization.");

    private string RequiredRedirectUri()
    {
        var redirectUri = RequiredSetting("Sonos:RedirectUri");
        if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new SonosAuthorizationNotConfiguredException(
                "Sonos:RedirectUri must be an absolute HTTPS URL registered with the Sonos integration.");
        }

        return redirectUri;
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("scope")] string? Scope,
        [property: JsonPropertyName("token_type")] string? TokenType);

    private sealed record TokenError([property: JsonPropertyName("error")] string? Error);
}
