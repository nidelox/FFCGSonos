using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
    public async Task NonOfficeGroupsUnsupportedCommandsAndSonosFailuresReturnErrors()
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
        playbackClient.Failure = new SonosControlApiException(HttpStatusCode.TooManyRequests);
        var sonosFailureResponse = await client.GetAsync("/api/sonos/groups");

        Assert.Equal(HttpStatusCode.NotFound, unknownGroupResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unsupportedCommandResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadGateway, sonosFailureResponse.StatusCode);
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
                        new SonosGroup("group-one", "Office", "PLAYBACK_STATE_PLAYING", ["player-one"]),
                        new SonosGroup("group-two", "Kitchen", "PLAYBACK_STATE_PAUSED", ["player-two"]),
                    ])
                : Task.FromException<IReadOnlyList<SonosGroup>>(Failure);
        }

        public Task<SonosPlaybackData> GetPlaybackAsync(
            string accessToken,
            string groupId,
            CancellationToken cancellationToken)
        {
            LastGroupId = groupId;
            return Task.FromResult(new SonosPlaybackData(
                groupId,
                "PLAYBACK_STATE_PLAYING",
                1000,
                true,
                false,
                true,
                null,
                null,
                40,
                false,
                false));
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
            Operations.Add($"{operation}:{groupId}");
            return Task.CompletedTask;
        }
    }
}
