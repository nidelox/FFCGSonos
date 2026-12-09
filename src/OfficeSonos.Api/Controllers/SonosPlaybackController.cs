using System.ComponentModel.DataAnnotations;
using System.Net;
using Azure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSonos.Api.Authorization;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Controllers;

[ApiController]
[Route("api/sonos")]
[Authorize(Policy = AuthorizationPolicies.Controller)]
public sealed class SonosPlaybackController(
    ISonosConnectionManager connectionManager,
    ISonosPlaybackClient playbackClient,
    ILogger<SonosPlaybackController> logger) : ControllerBase
{
    [HttpGet("groups")]
    public Task<IActionResult> GetGroups(CancellationToken cancellationToken) =>
        ExecuteWithConnectionAsync(async connection =>
        {
            var groups = await playbackClient.GetGroupsAsync(
                connection.Tokens.AccessToken,
                connection.HouseholdId,
                cancellationToken);
            return Ok(groups);
        }, cancellationToken);

    [HttpGet("groups/{groupId}/playback")]
    public Task<IActionResult> GetPlayback(string groupId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return Task.FromResult<IActionResult>(Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "A Sonos group ID is required."));
        }

        return ExecuteForGroupAsync(
            groupId,
            async (connection, selectedGroupId) => Ok(await playbackClient.GetPlaybackAsync(
                    connection.Tokens.AccessToken,
                    selectedGroupId,
                    cancellationToken)),
            cancellationToken);
    }

    [HttpPost("groups/{groupId}/commands/{command}")]
    public Task<IActionResult> SendPlaybackCommand(
        string groupId,
        string command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return Task.FromResult<IActionResult>(Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "A Sonos group ID is required."));
        }

        Func<string, string, CancellationToken, Task>? executeCommand = command.ToLowerInvariant() switch
        {
            "play" => playbackClient.PlayAsync,
            "pause" => playbackClient.PauseAsync,
            "skip-next" => playbackClient.SkipToNextTrackAsync,
            "skip-previous" => playbackClient.SkipToPreviousTrackAsync,
            _ => null,
        };
        if (executeCommand is null)
        {
            return Task.FromResult<IActionResult>(Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "The requested playback command is not supported."));
        }

        return ExecuteForGroupAsync(
            groupId,
            async (connection, selectedGroupId) =>
            {
                await executeCommand(
                    connection.Tokens.AccessToken,
                    selectedGroupId,
                    cancellationToken);
                return NoContent();
            },
            cancellationToken);
    }

    [HttpPut("groups/{groupId}/volume")]
    public Task<IActionResult> SetGroupVolume(
        string groupId,
        [FromBody] SetSonosGroupVolumeRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return Task.FromResult<IActionResult>(Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "A Sonos group ID is required."));
        }

        return ExecuteForGroupAsync(
            groupId,
            async (connection, selectedGroupId) =>
            {
                await playbackClient.SetGroupVolumeAsync(
                    connection.Tokens.AccessToken,
                    selectedGroupId,
                    request.Volume!.Value,
                    cancellationToken);
                return NoContent();
            },
            cancellationToken);
    }

    [HttpPut("groups/{groupId}/mute")]
    public Task<IActionResult> SetGroupMute(
        string groupId,
        [FromBody] SetSonosGroupMuteRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return Task.FromResult<IActionResult>(Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "A Sonos group ID is required."));
        }

        return ExecuteForGroupAsync(
            groupId,
            async (connection, selectedGroupId) =>
            {
                await playbackClient.SetGroupMuteAsync(
                    connection.Tokens.AccessToken,
                    selectedGroupId,
                    request.Muted!.Value,
                    cancellationToken);
                return NoContent();
            },
            cancellationToken);
    }

    private Task<IActionResult> ExecuteForGroupAsync(
        string groupId,
        Func<OfficeSonosConnection, string, Task<IActionResult>> operation,
        CancellationToken cancellationToken) =>
        ExecuteWithConnectionAsync(async connection =>
        {
            var groups = await playbackClient.GetGroupsAsync(
                connection.Tokens.AccessToken,
                connection.HouseholdId,
                cancellationToken);
            if (!groups.Any(group => string.Equals(group.Id, groupId, StringComparison.Ordinal)))
            {
                return NotFound(new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "The selected group is not part of the office Sonos household.",
                });
            }

            return await operation(connection, groupId);
        }, cancellationToken);

    private async Task<IActionResult> ExecuteWithConnectionAsync(
        Func<OfficeSonosConnection, Task<IActionResult>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            var connection = await connectionManager.GetUsableConnectionAsync(cancellationToken);
            if (connection is null)
            {
                return Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "The office Sonos system has not been connected.");
            }

            return await operation(connection);
        }
        catch (SonosConnectionRequiresAuthorizationException exception)
        {
            logger.LogWarning(exception, "The office Sonos authorization requires administrator action.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The office Sonos authorization requires administrator reconnection.");
        }
        catch (SonosControlApiException exception)
        {
            logger.LogWarning(
                "Sonos Control API returned HTTP {StatusCode}.",
                (int)exception.StatusCode);
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos did not complete the request.");
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "The Sonos Control API request failed.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos did not complete the request.");
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The Sonos Control API request timed out.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos did not respond before the request timed out.");
        }
        catch (InvalidDataException exception)
        {
            logger.LogError(exception, "Sonos returned invalid playback data.");
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Sonos returned an invalid response.");
        }
        catch (RequestFailedException exception)
        {
            logger.LogWarning(exception, "Sonos connection storage is temporarily unavailable.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The office Sonos connection could not be loaded.");
        }
        catch (SonosConnectionLeaseLostException exception)
        {
            logger.LogWarning(exception, "The Sonos connection lease was lost.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The office Sonos connection could not be loaded.");
        }
        catch (SonosConnectionConcurrencyException exception)
        {
            logger.LogWarning(exception, "The Sonos connection changed during the request.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The office Sonos connection changed during the request.");
        }
    }
}

public sealed record SetSonosGroupVolumeRequest(
    [Required]
    [Range(0, 100)]
    int? Volume);

public sealed record SetSonosGroupMuteRequest(
    [Required]
    bool? Muted);
