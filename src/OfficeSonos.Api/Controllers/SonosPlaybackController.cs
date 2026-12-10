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

    /// <summary>Gets the logical rooms and their volume states for an office group.</summary>
    [HttpGet("groups/{groupId}/rooms")]
    [ProducesResponseType(typeof(IReadOnlyList<SonosRoomResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<IActionResult> GetRooms(string groupId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return Task.FromResult<IActionResult>(Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "A Sonos group ID is required."));
        }

        return ExecuteWithConnectionAsync(async connection =>
        {
            var groups = await playbackClient.GetGroupsAsync(
                connection.Tokens.AccessToken,
                connection.HouseholdId,
                cancellationToken);
            var group = groups.FirstOrDefault(item =>
                string.Equals(item.Id, groupId, StringComparison.Ordinal));
            if (group is null)
            {
                return GroupUnavailable(groups);
            }

            var players = group.Players;
            if (players is null || group.PlayerIds.Count == 0
                || group.PlayerIds.Distinct(StringComparer.Ordinal).Count() != group.PlayerIds.Count
                || players.Count != group.PlayerIds.Count
                || players.Select(player => player.Id).Distinct(StringComparer.Ordinal).Count() != players.Count
                || group.PlayerIds.Any(id => !players.Any(player => player.Id == id)))
            {
                throw new InvalidDataException("Sonos returned incomplete group player data.");
            }

            var rooms = new List<SonosRoomResponse>(players.Count);
            foreach (var player in players)
            {
                try
                {
                    var volume = await playbackClient.GetPlayerVolumeAsync(
                        connection.Tokens.AccessToken,
                        player.Id,
                        cancellationToken);
                    rooms.Add(new SonosRoomResponse(player.Id, player.Name, volume, null));
                }
                catch (SonosControlApiException exception) when (
                    exception.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                {
                    logger.LogInformation("Sonos room membership changed; refreshing groups.");
                    var refreshedGroups = await playbackClient.GetGroupsAsync(
                        connection.Tokens.AccessToken,
                        connection.HouseholdId,
                        cancellationToken);
                    if (!refreshedGroups.Any(item => item.Id == groupId))
                    {
                        return GroupUnavailable(refreshedGroups);
                    }

                    return Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "Sonos room information changed. Refresh the room list.");
                }
                catch (SonosControlApiException exception) when (
                    exception.StatusCode != HttpStatusCode.TooManyRequests)
                {
                    logger.LogWarning("Sonos room volume request returned HTTP {StatusCode}.", (int)exception.StatusCode);
                    rooms.Add(new SonosRoomResponse(player.Id, player.Name, null, "Room volume could not be loaded."));
                }
                catch (HttpRequestException exception)
                {
                    logger.LogWarning(exception, "Sonos room volume request failed.");
                    rooms.Add(new SonosRoomResponse(player.Id, player.Name, null, "Room volume could not be loaded."));
                }
                catch (InvalidDataException exception)
                {
                    logger.LogWarning(exception, "Sonos returned invalid room volume data.");
                    rooms.Add(new SonosRoomResponse(player.Id, player.Name, null, "Room volume could not be loaded."));
                }
            }

            return Ok(rooms);
        }, cancellationToken);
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

    /// <summary>Seeks within the current track of an office group.</summary>
    [HttpPost("groups/{groupId}/seek")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> Seek(
        string groupId,
        [FromBody] SeekSonosPlaybackRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return Task.FromResult<IActionResult>(Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "A Sonos group ID is required."));
        }

        return ExecuteForGroupAsync(groupId, async (connection, selectedGroupId) =>
        {
            var playback = await playbackClient.GetPlaybackAsync(
                connection.Tokens.AccessToken, selectedGroupId, cancellationToken);
            if (playback.CanSeek != true || playback.PositionMillis is null or < 0
                || playback.CurrentItem?.DurationMillis is null or <= 0
                || request.PositionMillis > playback.CurrentItem.DurationMillis)
            {
                return Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Seeking is unavailable for the current playback.");
            }

            if (request.ItemId is not null && request.ItemId != playback.ItemId)
            {
                return Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "The current track changed before seeking.");
            }

            await playbackClient.SeekAsync(
                connection.Tokens.AccessToken,
                selectedGroupId,
                request.PositionMillis!.Value,
                request.ItemId ?? playback.ItemId,
                cancellationToken);
            return NoContent();
        }, cancellationToken);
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

    /// <summary>Sets the volume of a room in the selected office group.</summary>
    [HttpPut("groups/{groupId}/rooms/{playerId}/volume")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<IActionResult> SetRoomVolume(
        string groupId,
        string playerId,
        [FromBody] SetSonosGroupVolumeRequest request,
        CancellationToken cancellationToken) =>
        ExecuteForRoomAsync(groupId, playerId, async connection =>
        {
            var state = await playbackClient.GetPlayerVolumeAsync(
                connection.Tokens.AccessToken, playerId, cancellationToken);
            if (state.Fixed)
            {
                return Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "The room volume is fixed.");
            }

            await playbackClient.SetPlayerVolumeAsync(
                connection.Tokens.AccessToken, playerId, request.Volume!.Value, cancellationToken);
            return NoContent();
        }, cancellationToken);

    /// <summary>Sets the mute state of a room in the selected office group.</summary>
    [HttpPut("groups/{groupId}/rooms/{playerId}/mute")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<IActionResult> SetRoomMute(
        string groupId,
        string playerId,
        [FromBody] SetSonosGroupMuteRequest request,
        CancellationToken cancellationToken) =>
        ExecuteForRoomAsync(groupId, playerId, async connection =>
        {
            await playbackClient.SetPlayerMuteAsync(
                connection.Tokens.AccessToken, playerId, request.Muted!.Value, cancellationToken);
            return NoContent();
        }, cancellationToken);

    private Task<IActionResult> ExecuteForRoomAsync(
        string groupId,
        string playerId,
        Func<OfficeSonosConnection, Task<IActionResult>> operation,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(groupId) || string.IsNullOrWhiteSpace(playerId))
        {
            return Task.FromResult<IActionResult>(Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "A Sonos group and room ID are required."));
        }

        return ExecuteWithConnectionAsync(async connection =>
        {
            var groups = await playbackClient.GetGroupsAsync(
                connection.Tokens.AccessToken, connection.HouseholdId, cancellationToken);
            var group = groups.FirstOrDefault(item => item.Id == groupId);
            if (group is null)
            {
                return GroupUnavailable(groups);
            }

            if (!group.PlayerIds.Contains(playerId, StringComparer.Ordinal))
            {
                return Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "The room is not in the selected Sonos group.");
            }

            try
            {
                return await operation(connection);
            }
            catch (SonosControlApiException exception) when (
                exception.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                logger.LogInformation("Sonos room or group changed during a room command.");
                var refreshedGroups = await playbackClient.GetGroupsAsync(
                    connection.Tokens.AccessToken, connection.HouseholdId, cancellationToken);
                if (!refreshedGroups.Any(item => item.Id == groupId))
                {
                    return GroupUnavailable(refreshedGroups);
                }

                return Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Sonos room information changed. Refresh the room list.");
            }
        }, cancellationToken);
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
                return GroupUnavailable(groups);
            }

            try
            {
                return await operation(connection, groupId);
            }
            catch (SonosControlApiException exception) when (
                exception.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                logger.LogInformation(
                    "Sonos group {GroupId} disappeared during playback operation; refreshing groups.",
                    groupId);
                var refreshedGroups = await playbackClient.GetGroupsAsync(
                    connection.Tokens.AccessToken,
                    connection.HouseholdId,
                    cancellationToken);
                return GroupUnavailable(refreshedGroups);
            }
        }, cancellationToken);

    private IActionResult GroupUnavailable(IReadOnlyList<SonosGroup> groups)
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status404NotFound,
            Title = "The selected Sonos group is no longer available.",
            Detail = "The group list was refreshed. Select an available group to continue.",
        };
        problem.Extensions["groups"] = groups;
        return NotFound(problem);
    }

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
        catch (SonosControlApiException exception) when (
            exception.StatusCode == HttpStatusCode.TooManyRequests)
        {
            logger.LogWarning(
                "Sonos Control API rate-limited the request. Retry after {RetryAfter}.",
                exception.RetryAfter);
            if (exception.RetryAfter is not null)
            {
                Response.Headers.RetryAfter = exception.RetryAfter.ToString();
            }

            return SonosFailure(
                StatusCodes.Status429TooManyRequests,
                "Sonos is rate-limiting requests.");
        }
        catch (SonosControlApiException exception) when (
            exception.StatusCode is HttpStatusCode.BadRequest
                or HttpStatusCode.Conflict
                or HttpStatusCode.UnprocessableEntity)
        {
            logger.LogInformation(
                "Sonos Control API rejected the request with HTTP {StatusCode}.",
                (int)exception.StatusCode);
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Sonos rejected the request for the current playback source.");
        }
        catch (SonosControlApiException exception)
        {
            logger.LogWarning(
                "Sonos Control API returned HTTP {StatusCode}.",
                (int)exception.StatusCode);
            return SonosFailure(
                StatusCodes.Status502BadGateway,
                "Sonos did not complete the request.");
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "The Sonos Control API request failed.");
            return SonosFailure(
                StatusCodes.Status502BadGateway,
                "Sonos did not complete the request.");
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The Sonos Control API request timed out.");
            return SonosFailure(
                StatusCodes.Status502BadGateway,
                "Sonos did not respond before the request timed out.");
        }
        catch (InvalidDataException exception)
        {
            logger.LogError(exception, "Sonos returned invalid playback data.");
            return SonosFailure(
                StatusCodes.Status502BadGateway,
                "Sonos returned an invalid response.");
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

    private ObjectResult SonosFailure(int statusCode, string title)
    {
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
        };
        problem.Extensions["stateMayBeStale"] = true;
        return StatusCode(statusCode, problem);
    }
}

public sealed record SetSonosGroupVolumeRequest(
    [Required]
    [Range(0, 100)]
    int? Volume);

public sealed record SetSonosGroupMuteRequest(
    [Required]
    bool? Muted);

/// <summary>A room's confirmed volume state or an error when it cannot be loaded.</summary>
public sealed record SonosRoomResponse(
    string Id,
    string Name,
    SonosPlayerVolume? Volume,
    string? Error);

/// <summary>Specifies the position and optional track identity for a seek.</summary>
public sealed record SeekSonosPlaybackRequest(
    [Required]
    [Range(0, int.MaxValue)]
    int? PositionMillis,
    [StringLength(128, MinimumLength = 1)]
    string? ItemId);
