using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OfficeSonos.Api.Controllers;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Tests;

public sealed class SonosPlaybackControllerTests
{
    [Fact]
    public async Task ControllerCanReadGroupsAndPlaybackForSelectedHousehold()
    {
        var playbackClient = new FakeSonosPlaybackClient();
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var groupsResponse = await client.GetAsync("/api/sonos/groups");
        var groups = await groupsResponse.Content.ReadFromJsonAsync<SonosGroup[]>();
        var playbackResponse = await client.GetAsync("/api/sonos/groups/group-two/playback");
        var playback = await playbackResponse.Content.ReadFromJsonAsync<SonosPlaybackData>();

        Assert.Equal(HttpStatusCode.OK, groupsResponse.StatusCode);
        Assert.Contains(groups!, group => group.Id == "group-one");
        Assert.Contains(groups!, group => group.Id == "group-two");
        Assert.Equal("office-household", playbackClient.LastHouseholdId);
        Assert.Equal(HttpStatusCode.OK, playbackResponse.StatusCode);
        Assert.Equal("group-two", playback!.GroupId);
        Assert.Equal("group-two", playbackClient.LastGroupId);
    }

    [Fact]
    public async Task RoomsAreLimitedToTheSelectedOfficeGroup()
    {
        var playbackClient = new FakeSonosPlaybackClient();
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var response = await client.GetAsync("/api/sonos/groups/group-one/rooms");
        var rooms = await response.Content.ReadFromJsonAsync<SonosRoomResponse[]>();
        var foreignResponse = await client.GetAsync("/api/sonos/groups/foreign/rooms");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var room = Assert.Single(rooms!);
        Assert.Equal("player-one", room.Id);
        Assert.Equal("Office", room.Name);
        Assert.Equal(new SonosPlayerVolume(40, false, false), room.Volume);
        Assert.Null(room.Error);
        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
        Assert.Equal(["player-one"], playbackClient.RoomReads);
    }

    [Fact]
    public async Task PartialRoomReadFailureIsReportedWithoutInventingVolume()
    {
        var playbackClient = new FakeSonosPlaybackClient
        {
            RoomFailure = new HttpRequestException("Room unavailable"),
            FailedRoomId = "player-three",
            ExtraRoom = true,
        };
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var response = await client.GetAsync("/api/sonos/groups/group-one/rooms");
        var rooms = (await response.Content.ReadFromJsonAsync<SonosRoomResponse[]>())!;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, rooms.Length);
        Assert.NotNull(Assert.Single(rooms, item => item.Id == "player-one").Volume);
        var room = Assert.Single(rooms, item => item.Id == "player-three");
        Assert.Null(room.Volume);
        Assert.NotNull(room.Error);
    }

    [Fact]
    public async Task RoomReadsRequireControllerAccess()
    {
        var playbackClient = new FakeSonosPlaybackClient();
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Administrator");

        var response = await client.GetAsync("/api/sonos/groups/group-one/rooms");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(playbackClient.RoomReads);
    }

    [Fact]
    public async Task MissingRoomMetadataFailsExplicitly()
    {
        var playbackClient = new FakeSonosPlaybackClient { OmitRoomNames = true };
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var response = await client.GetAsync("/api/sonos/groups/group-one/rooms");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Empty(playbackClient.RoomReads);
    }

    [Fact]
    public async Task RoomCommandsValidateMembershipAndVolume()
    {
        var playbackClient = new FakeSonosPlaybackClient();
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var volume = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/rooms/player-one/volume", new SetSonosGroupVolumeRequest(50));
        var mute = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/rooms/player-one/mute", new SetSonosGroupMuteRequest(true));
        var foreign = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/rooms/player-two/mute", new SetSonosGroupMuteRequest(true));
        var invalid = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/rooms/player-one/volume", new SetSonosGroupVolumeRequest(101));

        Assert.Equal(HttpStatusCode.NoContent, volume.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, mute.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(["room-volume:player-one:50", "room-mute:player-one:True"], playbackClient.Operations);
    }

    [Fact]
    public async Task FixedRoomRejectsVolumeButAllowsMute()
    {
        var playbackClient = new FakeSonosPlaybackClient { FixedRoomVolume = true };
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var volume = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/rooms/player-one/volume", new SetSonosGroupVolumeRequest(50));
        var mute = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/rooms/player-one/mute", new SetSonosGroupMuteRequest(true));

        Assert.Equal(HttpStatusCode.Conflict, volume.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, mute.StatusCode);
        Assert.Equal(["room-mute:player-one:True"], playbackClient.Operations);
    }

    [Fact]
    public async Task RoomCommandFailureAndUnauthorizedAccessAreReported()
    {
        var playbackClient = new FakeSonosPlaybackClient
        {
            CommandFailure = new SonosControlApiException(HttpStatusCode.Gone),
        };
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");
        using var administrator = CreateClient(factory, "Sonos.Administrator");

        var changed = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/rooms/player-one/mute", new SetSonosGroupMuteRequest(true));
        var forbidden = await administrator.PutAsJsonAsync(
            "/api/sonos/groups/group-one/rooms/player-one/mute", new SetSonosGroupMuteRequest(true));

        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(2, playbackClient.GroupListRequests);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Empty(playbackClient.Operations);
    }

    [Fact]
    public async Task SeekValidatesTrackCapabilityAndPosition()
    {
        var playbackClient = new FakeSonosPlaybackClient { SeekAllowed = true, CurrentItemId = "track-one" };
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");
        using var administrator = CreateClient(factory, "Sonos.Administrator");

        var success = await client.PostAsJsonAsync(
            "/api/sonos/groups/group-one/seek", new SeekSonosPlaybackRequest(5000, "track-one"));
        var changed = await client.PostAsJsonAsync(
            "/api/sonos/groups/group-one/seek", new SeekSonosPlaybackRequest(5000, "old-track"));
        var negative = await client.PostAsJsonAsync(
            "/api/sonos/groups/group-one/seek", new SeekSonosPlaybackRequest(-1, "track-one"));
        var tooLong = await client.PostAsJsonAsync(
            "/api/sonos/groups/group-one/seek", new SeekSonosPlaybackRequest(120001, "track-one"));
        var foreign = await client.PostAsJsonAsync(
            "/api/sonos/groups/foreign/seek", new SeekSonosPlaybackRequest(5000, "track-one"));
        var forbidden = await administrator.PostAsJsonAsync(
            "/api/sonos/groups/group-one/seek", new SeekSonosPlaybackRequest(5000, "track-one"));
        playbackClient.SeekAllowed = false;
        var unsupported = await client.PostAsJsonAsync(
            "/api/sonos/groups/group-one/seek", new SeekSonosPlaybackRequest(5000, "track-one"));
        playbackClient.SeekAllowed = null;
        var unknown = await client.PostAsJsonAsync(
            "/api/sonos/groups/group-one/seek", new SeekSonosPlaybackRequest(5000, "track-one"));
        playbackClient.SeekAllowed = true;
        playbackClient.CommandFailure = new SonosControlApiException(HttpStatusCode.BadRequest);
        var rejected = await client.PostAsJsonAsync(
            "/api/sonos/groups/group-one/seek", new SeekSonosPlaybackRequest(5000, "track-one"));

        Assert.Equal(HttpStatusCode.NoContent, success.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, unsupported.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal(["seek:group-one:5000:track-one"], playbackClient.Operations);
    }

    [Fact]
    public async Task RoomCommandsRecheckMembershipAfterGroupChanges()
    {
        var playbackClient = new FakeSonosPlaybackClient();
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");
        var initial = await client.GetAsync("/api/sonos/groups/group-one/rooms");
        playbackClient.RemoveRoom = true;

        var response = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/rooms/player-one/mute", new SetSonosGroupMuteRequest(true));

        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(playbackClient.Operations);
    }

    [Fact]
    public async Task AdministratorAndUnassignedUsersCannotUsePlaybackEndpoints()
    {
        var playbackClient = new FakeSonosPlaybackClient();
        using var factory = CreateFactory(playbackClient);
        using var administratorClient = CreateClient(factory, "Sonos.Administrator");
        using var unassignedClient = CreateClient(factory, role: null);

        var administratorResponse = await administratorClient.GetAsync("/api/sonos/groups");
        var unassignedResponse = await unassignedClient.GetAsync("/api/sonos/groups");

        Assert.Equal(HttpStatusCode.Forbidden, administratorResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unassignedResponse.StatusCode);
        Assert.Equal(0, playbackClient.GroupListRequests);
    }

    [Fact]
    public async Task CommandsVolumeAndMuteAreDispatchedToTheSelectedGroup()
    {
        var playbackClient = new FakeSonosPlaybackClient();
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var commandResponse = await client.PostAsync(
            "/api/sonos/groups/group-one/commands/skip-next",
            content: null);
        var volumeResponse = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/volume",
            new SetSonosGroupVolumeRequest(100));
        var muteResponse = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/mute",
            new SetSonosGroupMuteRequest(true));

        Assert.Equal(HttpStatusCode.NoContent, commandResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, volumeResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, muteResponse.StatusCode);
        Assert.Contains("skip-next:group-one", playbackClient.Operations);
        Assert.Contains("volume:group-one:100", playbackClient.Operations);
        Assert.Contains("mute:group-one:True", playbackClient.Operations);
    }

    [Fact]
    public async Task InvalidVolumeIsRejectedWithoutSendingACommand()
    {
        var playbackClient = new FakeSonosPlaybackClient();
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var response = await client.PutAsJsonAsync(
            "/api/sonos/groups/group-one/volume",
            new SetSonosGroupVolumeRequest(101));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(playbackClient.Operations);
        Assert.Equal(0, playbackClient.GroupListRequests);
    }

    [Fact]
    public async Task VanishedGroupRefreshesTheGroupListAndRequiresReselection()
    {
        var playbackClient = new FakeSonosPlaybackClient
        {
            PlaybackFailure = new SonosControlApiException(HttpStatusCode.NotFound),
        };
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var response = await client.GetAsync("/api/sonos/groups/group-one/playback");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(2, playbackClient.GroupListRequests);
        Assert.Equal(2, problem.GetProperty("groups").GetArrayLength());
        Assert.Contains("no longer available", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task SonosRateLimitPreservesRetryAfterAndMarksStateStale()
    {
        var playbackClient = new FakeSonosPlaybackClient
        {
            Failure = new SonosControlApiException(
                HttpStatusCode.TooManyRequests,
                retryAfter: new RetryConditionHeaderValue(TimeSpan.FromSeconds(30))),
        };
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var response = await client.GetAsync("/api/sonos/groups");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter!.Delta);
        Assert.True(problem.GetProperty("stateMayBeStale").GetBoolean());
    }

    [Fact]
    public async Task NonOfficeGroupsUnsupportedCommandsAndSonosOutagesReturnErrors()
    {
        var playbackClient = new FakeSonosPlaybackClient();
        using var factory = CreateFactory(playbackClient);
        using var client = CreateClient(factory, "Sonos.Controller");

        var unknownGroupResponse = await client.PostAsync(
            "/api/sonos/groups/not-in-office/commands/play",
            content: null);
        var unsupportedCommandResponse = await client.PostAsync(
            "/api/sonos/groups/group-one/commands/seek",
            content: null);
        playbackClient.CommandFailure = new SonosControlApiException(HttpStatusCode.BadRequest);
        var rejectedCommandResponse = await client.PostAsync(
            "/api/sonos/groups/group-one/commands/skip-next",
            content: null);
        playbackClient.Failure = new HttpRequestException("Sonos is unavailable.");
        var sonosFailureResponse = await client.GetAsync("/api/sonos/groups");
        var failureProblem = await sonosFailureResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.NotFound, unknownGroupResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unsupportedCommandResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, rejectedCommandResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadGateway, sonosFailureResponse.StatusCode);
        Assert.True(failureProblem.GetProperty("stateMayBeStale").GetBoolean());
        Assert.DoesNotContain("play:not-in-office", playbackClient.Operations);
    }

    private static EntraApiFactory CreateFactory(ISonosPlaybackClient playbackClient) =>
        new()
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<ISonosConnectionManager>();
                services.RemoveAll<ISonosPlaybackClient>();
                services.AddSingleton<ISonosConnectionManager>(new FakeSonosConnectionManager());
                services.AddSingleton<ISonosPlaybackClient>(playbackClient);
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

    private sealed class FakeSonosConnectionManager : ISonosConnectionManager
    {
        public Task<OfficeSonosConnection?> GetUsableConnectionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<OfficeSonosConnection?>(new OfficeSonosConnection(
                "office-household",
                new SonosTokenSet(
                    "access-token",
                    "refresh-token",
                    DateTimeOffset.UtcNow.AddHours(1),
                    "playback-control-all"),
                DateTimeOffset.UtcNow));
    }

    private sealed class FakeSonosPlaybackClient : ISonosPlaybackClient
    {
        public string? LastHouseholdId { get; private set; }
        public string? LastGroupId { get; private set; }
        public int GroupListRequests { get; private set; }
        public Exception? Failure { get; set; }
        public Exception? PlaybackFailure { get; set; }
        public Exception? CommandFailure { get; set; }
        public Exception? RoomFailure { get; set; }
        public string? FailedRoomId { get; set; }
        public bool ExtraRoom { get; set; }
        public bool FixedRoomVolume { get; set; }
        public bool RemoveRoom { get; set; }
        public bool? SeekAllowed { get; set; }
        public string? CurrentItemId { get; set; }
        public bool OmitRoomNames { get; set; }
        public List<string> RoomReads { get; } = [];
        public List<string> Operations { get; } = [];

        public Task<IReadOnlyList<SonosGroup>> GetGroupsAsync(
            string accessToken,
            string householdId,
            CancellationToken cancellationToken)
        {
            GroupListRequests++;
            LastHouseholdId = householdId;
            return Failure is null
                ? Task.FromResult<IReadOnlyList<SonosGroup>>(
                    [
                        new SonosGroup("group-one", "Office", "PLAYBACK_STATE_PLAYING",
                            RemoveRoom ? [] : ExtraRoom ? ["player-one", "player-three"] : ["player-one"],
                            OmitRoomNames ? [] : ExtraRoom
                                ? [new SonosPlayer("player-one", "Office"), new SonosPlayer("player-three", "Lounge")]
                                : [new SonosPlayer("player-one", "Office")]),
                        new SonosGroup("group-two", "Kitchen", "PLAYBACK_STATE_PAUSED", ["player-two"],
                            [new SonosPlayer("player-two", "Kitchen")]),
                    ])
                : Task.FromException<IReadOnlyList<SonosGroup>>(Failure);
        }

        public Task<SonosPlayerVolume> GetPlayerVolumeAsync(
            string accessToken,
            string playerId,
            CancellationToken cancellationToken)
        {
            RoomReads.Add(playerId);
            return RoomFailure is null || (FailedRoomId is not null && FailedRoomId != playerId)
                ? Task.FromResult(new SonosPlayerVolume(40, false, FixedRoomVolume))
                : Task.FromException<SonosPlayerVolume>(RoomFailure);
        }

        public Task SetPlayerVolumeAsync(
            string accessToken, string playerId, int volume, CancellationToken cancellationToken) =>
            RecordOperationAsync("room-volume", $"{playerId}:{volume}");

        public Task SetPlayerMuteAsync(
            string accessToken, string playerId, bool muted, CancellationToken cancellationToken) =>
            RecordOperationAsync("room-mute", $"{playerId}:{muted}");

        public Task SeekAsync(
            string accessToken, string groupId, int positionMillis, string? itemId, CancellationToken cancellationToken) =>
            RecordOperationAsync("seek", $"{groupId}:{positionMillis}:{itemId}");

        public Task<SonosPlaybackData> GetPlaybackAsync(
            string accessToken,
            string groupId,
            CancellationToken cancellationToken)
        {
            LastGroupId = groupId;
            if (PlaybackFailure is not null)
            {
                return Task.FromException<SonosPlaybackData>(PlaybackFailure);
            }

            return Task.FromResult(new SonosPlaybackData(
                groupId,
                "PLAYBACK_STATE_PLAYING",
                1000,
                true,
                false,
                true,
                new SonosCurrentItem("Track", null, null, null, null, 120000),
                null,
                40,
                false,
                false,
                SeekAllowed,
                CurrentItemId));
        }

        public Task SetGroupVolumeAsync(
            string accessToken,
            string groupId,
            int volume,
            CancellationToken cancellationToken)
        {
            Operations.Add($"volume:{groupId}:{volume}");
            return Task.CompletedTask;
        }

        public Task SetGroupMuteAsync(
            string accessToken,
            string groupId,
            bool muted,
            CancellationToken cancellationToken)
        {
            Operations.Add($"mute:{groupId}:{muted}");
            return Task.CompletedTask;
        }

        public Task PlayAsync(string accessToken, string groupId, CancellationToken cancellationToken) =>
            RecordOperationAsync("play", groupId);

        public Task PauseAsync(string accessToken, string groupId, CancellationToken cancellationToken) =>
            RecordOperationAsync("pause", groupId);

        public Task SkipToNextTrackAsync(string accessToken, string groupId, CancellationToken cancellationToken) =>
            RecordOperationAsync("skip-next", groupId);

        public Task SkipToPreviousTrackAsync(string accessToken, string groupId, CancellationToken cancellationToken) =>
            RecordOperationAsync("skip-previous", groupId);

        private Task RecordOperationAsync(string operation, string groupId)
        {
            if (CommandFailure is not null)
            {
                return Task.FromException(CommandFailure);
            }

            Operations.Add($"{operation}:{groupId}");
            return Task.CompletedTask;
        }
    }
}
