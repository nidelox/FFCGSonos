using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using OfficeSonos.Api.Sonos;

namespace OfficeSonos.Api.Tests;

public sealed class SonosPlaybackClientTests
{
    [Fact]
    public async Task GetGroupsUsesSelectedHouseholdAndMapsExistingGroups()
    {
        var requests = new ConcurrentBag<CapturedRequest>();
        using var httpClient = new HttpClient(new CallbackHttpMessageHandler((request, _) =>
        {
            requests.Add(CapturedRequest.From(request));
            return Task.FromResult(JsonResponse(
                """{"groups":[{"id":"group-one","name":"Office","playbackState":"PLAYBACK_STATE_PLAYING","playerIds":["player-one"]}],"players":[{"id":"player-one","name":"Office","deviceIds":["player-one","bonded-device"]},{"id":"player-two","name":"Kitchen"}]}"""));
        }));
        var client = new SonosPlaybackClient(httpClient);

        var groups = await client.GetGroupsAsync("sonos-access-token", "office-household", CancellationToken.None);

        var request = Assert.Single(requests);
        Assert.Equal(
            "https://api.ws.sonos.com/control/api/v1/households/office-household/groups",
            request.Uri);
        Assert.Equal("Bearer sonos-access-token", request.Authorization);
        var group = Assert.Single(groups);
        Assert.Equal("group-one", group.Id);
        Assert.Equal("Office", group.Name);
        Assert.Equal("PLAYBACK_STATE_PLAYING", group.PlaybackState);
        Assert.Equal("player-one", Assert.Single(group.PlayerIds));
        Assert.Equal(new SonosPlayer("player-one", "Office"), Assert.Single(group.Players!));
    }

    [Fact]
    public async Task GetPlayerVolumeValidatesAndMapsState()
    {
        using var httpClient = new HttpClient(new CallbackHttpMessageHandler((request, _) =>
        {
            Assert.EndsWith("/players/player-one/playerVolume", request.RequestUri!.AbsolutePath);
            return Task.FromResult(JsonResponse("""{"volume":30,"muted":true,"fixed":false}"""));
        }));
        var client = new SonosPlaybackClient(httpClient);

        var result = await client.GetPlayerVolumeAsync("token", "player-one", CancellationToken.None);

        Assert.Equal(new SonosPlayerVolume(30, true, false), result);
    }

    [Fact]
    public async Task GetPlayerVolumeRejectsMissingState()
    {
        using var httpClient = new HttpClient(new CallbackHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse("""{"volume":30,"muted":true}"""))));
        var client = new SonosPlaybackClient(httpClient);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.GetPlayerVolumeAsync("token", "player-one", CancellationToken.None));
    }

    [Fact]
    public async Task GetPlaybackCombinesStatusMetadataAndVolumeForTheTargetGroup()
    {
        var requests = new ConcurrentBag<CapturedRequest>();
        using var httpClient = new HttpClient(new CallbackHttpMessageHandler((request, _) =>
        {
            requests.Add(CapturedRequest.From(request));
            var response = request.RequestUri!.AbsolutePath switch
            {
                "/control/api/v1/groups/group-one/playback" =>
                    """{"playbackState":"PLAYBACK_STATE_PLAYING","positionMillis":1000,"itemId":"track-one","availablePlaybackActions":{"canSkip":true,"canSkipBack":false,"canPause":true,"canSeek":true}}""",
                "/control/api/v1/groups/group-one/playbackMetadata" =>
                    """{"container":{"name":"Office Playlist","service":{"name":"Music Service"}},"currentItem":{"track":{"name":"Track","artist":{"name":"Artist"},"album":{"name":"Album","imageUrl":"https://images.example/album.jpg"},"durationMillis":120000}}}""",
                "/control/api/v1/groups/group-one/groupVolume" =>
                    """{"volume":42,"muted":false,"fixed":false}""",
                _ => throw new InvalidOperationException($"Unexpected Sonos URI: {request.RequestUri}"),
            };
            return Task.FromResult(JsonResponse(response));
        }));
        var client = new SonosPlaybackClient(httpClient);

        var playback = await client.GetPlaybackAsync("sonos-access-token", "group-one", CancellationToken.None);

        Assert.Equal(3, requests.Count);
        Assert.All(requests, request =>
        {
            Assert.StartsWith("https://api.ws.sonos.com/control/api/v1/groups/group-one/", request.Uri);
            Assert.Equal("Bearer sonos-access-token", request.Authorization);
        });
        Assert.Equal("PLAYBACK_STATE_PLAYING", playback.PlaybackState);
        Assert.True(playback.CanSkip);
        Assert.False(playback.CanSkipBack);
        Assert.True(playback.CanSeek);
        Assert.Equal("track-one", playback.ItemId);
        Assert.Equal("Track", playback.CurrentItem!.Title);
        Assert.Equal("Artist", playback.CurrentItem.Artist);
        Assert.Equal("Album", playback.CurrentItem.Album);
        Assert.Equal("https://images.example/album.jpg", playback.CurrentItem.ImageUrl);
        Assert.Equal("Music Service", playback.CurrentItem.ServiceName);
        Assert.Equal(42, playback.Volume);
        Assert.False(playback.Muted);
    }

    [Fact]
    public async Task CommandsAndVolumeUseSonosGroupEndpoints()
    {
        var requests = new ConcurrentBag<CapturedRequest>();
        using var httpClient = new HttpClient(new CallbackHttpMessageHandler(async (request, cancellationToken) =>
        {
            requests.Add(await CapturedRequest.FromAsync(request, cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        var client = new SonosPlaybackClient(httpClient);

        await client.SetGroupVolumeAsync("token", "group-one", 100, CancellationToken.None);
        await client.SetGroupMuteAsync("token", "group-one", true, CancellationToken.None);
        await client.SetPlayerVolumeAsync("token", "player-one", 25, CancellationToken.None);
        await client.SetPlayerMuteAsync("token", "player-one", true, CancellationToken.None);
        await client.SeekAsync("token", "group-one", 30000, "track-one", CancellationToken.None);
        await client.SeekAsync("token", "group-one", 15000, null, CancellationToken.None);
        await client.PlayAsync("token", "group-one", CancellationToken.None);
        await client.PauseAsync("token", "group-one", CancellationToken.None);
        await client.SkipToNextTrackAsync("token", "group-one", CancellationToken.None);
        await client.SkipToPreviousTrackAsync("token", "group-one", CancellationToken.None);

        var capturedRequests = requests.ToArray();
        Assert.Equal(10, capturedRequests.Length);
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/groups/group-one/playback/seek", StringComparison.Ordinal)
            && request.Body == """{"positionMillis":30000,"itemId":"track-one"}""");
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/groups/group-one/playback/seek", StringComparison.Ordinal)
            && request.Body == """{"positionMillis":15000}""");
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/players/player-one/playerVolume", StringComparison.Ordinal)
            && request.Body == """{"volume":25}""");
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/players/player-one/playerVolume/mute", StringComparison.Ordinal)
            && request.Body == """{"muted":true}""");
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/groups/group-one/groupVolume", StringComparison.Ordinal)
            && request.Body == """{"volume":100}""");
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/groups/group-one/groupVolume/mute", StringComparison.Ordinal)
            && request.Body == """{"muted":true}""");
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/groups/group-one/playback/play", StringComparison.Ordinal)
            && request.Body.Length == 0);
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/groups/group-one/playback/pause", StringComparison.Ordinal));
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/groups/group-one/playback/skipToNextTrack", StringComparison.Ordinal));
        Assert.Contains(capturedRequests, request =>
            request.Uri.EndsWith("/groups/group-one/playback/skipToPreviousTrack", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SonosFailuresAreReturnedAsTypedErrors()
    {
        using var httpClient = new HttpClient(new CallbackHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
            return Task.FromResult(response);
        }));
        var client = new SonosPlaybackClient(httpClient);

        var exception = await Assert.ThrowsAsync<SonosControlApiException>(() =>
            client.GetGroupsAsync("token", "office-household", CancellationToken.None));

        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), exception.RetryAfter!.Delta);
    }

    private static HttpResponseMessage JsonResponse(string content) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(content, new MediaTypeHeaderValue("application/json")),
        };

    private sealed record CapturedRequest(string Uri, string? Authorization, string Body)
    {
        public static CapturedRequest From(HttpRequestMessage request) =>
            new(
                request.RequestUri!.ToString(),
                request.Headers.Authorization?.ToString(),
                string.Empty);

        public static async Task<CapturedRequest> FromAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            new(
                request.RequestUri!.ToString(),
                request.Headers.Authorization?.ToString(),
                request.Content is null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken));
    }

    private sealed class CallbackHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => callback(request, cancellationToken);
    }
}
