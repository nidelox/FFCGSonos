using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OfficeSonos.Api.Sonos;

public sealed record SonosHousehold(string Id);

public interface ISonosHouseholdClient
{
    Task<IReadOnlyList<SonosHousehold>> GetHouseholdsAsync(
        string accessToken,
        CancellationToken cancellationToken);
}

public sealed class SonosHouseholdClient(HttpClient httpClient) : ISonosHouseholdClient
{
    private static readonly Uri HouseholdsUri = new("https://api.ws.sonos.com/control/api/v1/households");

    public async Task<IReadOnlyList<SonosHousehold>> GetHouseholdsAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, HouseholdsUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<HouseholdsResponse>(
            cancellationToken: cancellationToken);
        if (result?.Households is null
            || result.Households.Any(household => string.IsNullOrWhiteSpace(household.Id)))
        {
            throw new InvalidDataException("Sonos returned an invalid household list.");
        }

        return result.Households;
    }

    private sealed record HouseholdsResponse(
        [property: JsonPropertyName("households")] IReadOnlyList<SonosHousehold>? Households);
}
