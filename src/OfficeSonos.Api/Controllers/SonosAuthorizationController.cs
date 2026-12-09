using System.Security.Cryptography;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Azure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using OfficeSonos.Api.Authorization;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Controllers;

[ApiController]
[Route("api/sonos/authorization")]
public sealed class SonosAuthorizationController(
    ISonosAuthorizationStateStore stateStore,
    ISonosAuthorizationClient sonosAuthorizationClient,
    IStagedSonosAuthorizationStore stagedAuthorizationStore,
    ISonosHouseholdClient householdClient,
    IOfficeSonosConnectionStore connectionStore,
    TimeProvider timeProvider,
    ILogger<SonosAuthorizationController> logger) : ControllerBase
{
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);
    private const string BrowserBindingCookie = "__Host-office-sonos-auth";
    private const string ApplicationPath = "/";

    [HttpPost("start")]
    [Authorize(Policy = AuthorizationPolicies.Administrator)]
    public async Task<IActionResult> StartAuthorization(CancellationToken cancellationToken)
    {
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var browserBinding = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var expiresAt = timeProvider.GetUtcNow().Add(StateLifetime);
        string authorizationUri;

        try
        {
            authorizationUri = sonosAuthorizationClient.CreateAuthorizationUri(state);
            await stateStore.CreateAsync(state, browserBinding, expiresAt, cancellationToken);
        }
        catch (SonosAuthorizationNotConfiguredException exception)
        {
            logger.LogError(exception, "Sonos authorization is not configured.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Sonos authorization is not configured.");
        }
        catch (SonosAuthorizationStateStoreUnavailableException exception)
        {
            logger.LogError(exception, "Sonos authorization state storage is not configured.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Sonos authorization state storage is not configured.");
        }

        Response.Cookies.Append(BrowserBindingCookie, browserBinding, CreateCookieOptions(StateLifetime));
        return Ok(new { authorizationUrl = authorizationUri });
    }

    [HttpGet("~/api/sonos/callback")]
    [AllowAnonymous]
    public async Task<IActionResult> Callback(
        [FromQuery] string? state,
        [FromQuery] string? code,
        [FromQuery] string? error,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(state)
            || !Request.Cookies.TryGetValue(BrowserBindingCookie, out var browserBinding))
        {
            return RedirectToAuthorizationResult("invalid");
        }

        SonosAuthorizationStateResult stateResult;
        try
        {
            stateResult = await stateStore.ConsumeAsync(
                state,
                browserBinding,
                timeProvider.GetUtcNow(),
                cancellationToken);
        }
        catch (SonosAuthorizationStateStoreUnavailableException exception)
        {
            logger.LogError(exception, "Sonos authorization state storage is not configured.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Sonos authorization state storage is not configured.");
        }

        if (stateResult == SonosAuthorizationStateResult.BrowserMismatch)
        {
            return RedirectToAuthorizationResult("invalid");
        }

        if (stateResult == SonosAuthorizationStateResult.Expired)
        {
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult("expired");
        }

        if (stateResult != SonosAuthorizationStateResult.Consumed)
        {
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult("invalid");
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult(
                string.Equals(error, "access_denied", StringComparison.Ordinal)
                    ? "cancelled"
                    : "failed");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult("failed");
        }

        try
        {
            var tokenSet = await sonosAuthorizationClient.ExchangeAuthorizationCodeAsync(code, cancellationToken);
            stagedAuthorizationStore.Store(
                browserBinding,
                tokenSet,
                timeProvider.GetUtcNow().Add(StateLifetime));
            Response.Cookies.Append(
                BrowserBindingCookie,
                browserBinding,
                CreateCookieOptions(StateLifetime));
            return RedirectToAuthorizationResult("complete");
        }
        catch (SonosAuthorizationNotConfiguredException exception)
        {
            logger.LogError(exception, "Sonos token exchange is not configured.");
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult("failed");
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Sonos authorization code exchange failed.");
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult("failed");
        }
        catch (RequestFailedException exception)
        {
            logger.LogError(
                "Sonos client secret lookup failed with Key Vault status {Status}.",
                exception.Status);
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult("failed");
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Sonos authorization code exchange timed out.");
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult("failed");
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "Sonos returned an unreadable authorization response.");
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult("failed");
        }
        catch (InvalidDataException exception)
        {
            logger.LogError(exception, "Sonos returned an invalid authorization response.");
            ClearBrowserBindingCookie();
            return RedirectToAuthorizationResult("failed");
        }
    }

    [HttpGet("households")]
    [Authorize(Policy = AuthorizationPolicies.Administrator)]
    public async Task<IActionResult> GetHouseholds(CancellationToken cancellationToken)
    {
        if (!TryGetPendingAuthorization(out var browserBinding, out var tokenSet) || tokenSet is null)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Complete Sonos authorization before selecting a household.");
        }

        IReadOnlyList<SonosHousehold> households;
        try
        {
            households = await householdClient.GetHouseholdsAsync(tokenSet.AccessToken, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Sonos household discovery failed.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos households could not be loaded. The current connection was not changed.");
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Sonos household discovery timed out.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos household discovery timed out. The current connection was not changed.");
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "Sonos returned an unreadable household list.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos returned an invalid household list. The current connection was not changed.");
        }
        catch (InvalidDataException exception)
        {
            logger.LogError(exception, "Sonos returned an invalid household list.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos returned an invalid household list. The current connection was not changed.");
        }

        if (households.Count == 0)
        {
            return Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "No Sonos households are available. The current connection was not changed.");
        }

        if (households.Count > 1)
        {
            return Ok(new SonosHouseholdSelectionResponse(
                "selectionRequired",
                null,
                households.Select(household => household.Id).ToArray()));
        }

        var householdId = households[0].Id;
        await connectionStore.ReplaceAsync(
            new OfficeSonosConnection(householdId, tokenSet, timeProvider.GetUtcNow()),
            cancellationToken);
        stagedAuthorizationStore.Remove(browserBinding);
        ClearBrowserBindingCookie();
        return Ok(new SonosHouseholdSelectionResponse("connected", householdId, []));
    }

    [HttpPost("households")]
    [Authorize(Policy = AuthorizationPolicies.Administrator)]
    public async Task<IActionResult> SelectHousehold(
        [FromBody] SelectSonosHouseholdRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetPendingAuthorization(out var browserBinding, out var tokenSet) || tokenSet is null)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Complete Sonos authorization before selecting a household.");
        }

        IReadOnlyList<SonosHousehold> households;
        try
        {
            households = await householdClient.GetHouseholdsAsync(tokenSet.AccessToken, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Sonos household discovery failed during selection.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos households could not be verified. The current connection was not changed.");
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Sonos household verification timed out.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos household verification timed out. The current connection was not changed.");
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "Sonos returned an unreadable household list during selection.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos returned an invalid household list. The current connection was not changed.");
        }
        catch (InvalidDataException exception)
        {
            logger.LogError(exception, "Sonos returned an invalid household list during selection.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos returned an invalid household list. The current connection was not changed.");
        }

        if (!households.Any(household =>
                string.Equals(household.Id, request.HouseholdId, StringComparison.Ordinal)))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Select a household returned by Sonos.",
            });
        }

        await connectionStore.ReplaceAsync(
            new OfficeSonosConnection(request.HouseholdId, tokenSet, timeProvider.GetUtcNow()),
            cancellationToken);
        stagedAuthorizationStore.Remove(browserBinding);
        ClearBrowserBindingCookie();
        return Ok(new SonosHouseholdSelectionResponse("connected", request.HouseholdId, []));
    }

    [HttpDelete("pending")]
    [Authorize(Policy = AuthorizationPolicies.Administrator)]
    public IActionResult CancelPendingAuthorization()
    {
        if (!Request.Cookies.TryGetValue(BrowserBindingCookie, out var browserBinding)
            || !stagedAuthorizationStore.TryGet(browserBinding, timeProvider.GetUtcNow(), out _))
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "There is no pending Sonos connection to cancel.");
        }

        stagedAuthorizationStore.Remove(browserBinding);
        ClearBrowserBindingCookie();
        return NoContent();
    }

    private bool TryGetPendingAuthorization(out string browserBinding, out SonosTokenSet? tokenSet)
    {
        if (Request.Cookies.TryGetValue(BrowserBindingCookie, out var cookieValue)
            && stagedAuthorizationStore.TryGet(cookieValue, timeProvider.GetUtcNow(), out var pendingTokenSet)
            && pendingTokenSet is not null)
        {
            browserBinding = cookieValue;
            tokenSet = pendingTokenSet;
            return true;
        }

        browserBinding = string.Empty;
        tokenSet = null;
        return false;
    }

    private IActionResult RedirectToAuthorizationResult(string result) =>
        Redirect(QueryHelpers.AddQueryString(ApplicationPath, "sonosAuthorization", result));

    private void ClearBrowserBindingCookie() =>
        Response.Cookies.Delete(BrowserBindingCookie, CreateCookieOptions(TimeSpan.Zero));

    private static CookieOptions CreateCookieOptions(TimeSpan maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = ApplicationPath,
        MaxAge = maxAge,
    };
}

public sealed record SonosHouseholdSelectionResponse(
    string Status,
    string? HouseholdId,
    IReadOnlyList<string> Households);

public sealed record SelectSonosHouseholdRequest(
    [param: Required] string HouseholdId);
