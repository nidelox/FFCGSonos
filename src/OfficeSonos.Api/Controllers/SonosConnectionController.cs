using Azure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSonos.Api.Authorization;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Controllers;

[ApiController]
[Route("api/sonos/connection")]
[Authorize(Policy = AuthorizationPolicies.ControllerOrAdministrator)]
public sealed class SonosConnectionController(
    ISonosConnectionManager connectionManager,
    ILogger<SonosConnectionController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SonosConnectionStatusResponse>> GetStatus(
        CancellationToken cancellationToken)
    {
        try
        {
            var connection = await connectionManager.GetUsableConnectionAsync(cancellationToken);
            return connection is null
                ? Ok(new SonosConnectionStatusResponse("notConnected", null))
                : Ok(new SonosConnectionStatusResponse("connected", connection.HouseholdId));
        }
        catch (SonosConnectionRequiresAuthorizationException)
        {
            return Ok(new SonosConnectionStatusResponse("reauthorizationRequired", null));
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Sonos connection status request timed out.");
            return Ok(new SonosConnectionStatusResponse("temporarilyUnavailable", null));
        }
        catch (Exception exception) when (
            exception is HttpRequestException
                or RequestFailedException
                or SonosConnectionLeaseLostException
                or SonosConnectionConcurrencyException)
        {
            logger.LogWarning(exception, "Sonos connection status is temporarily unavailable.");
            return Ok(new SonosConnectionStatusResponse("temporarilyUnavailable", null));
        }
    }
}

public sealed record SonosConnectionStatusResponse(string Status, string? HouseholdId);
