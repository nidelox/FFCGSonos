using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace OfficeSonos.Api.Sonos;

public sealed record SonosGroup(
    string Id,
    string Name,
    string? PlaybackState,
    IReadOnlyList<string> PlayerIds,
    IReadOnlyList<SonosPlayer>? Players = null);

/// <summary>A logical Sonos player and its room name.</summary>
public sealed record SonosPlayer(string Id, string Name);

/// <summary>The current volume state of a logical Sonos player.</summary>
public sealed record SonosPlayerVolume(int Volume, bool Muted, bool Fixed);

public sealed record SonosCurrentItem(
    string? Title,
    string? Artist,
    string? Album,
    string? ImageUrl,
    string? ServiceName,
    int? DurationMillis);

public sealed record SonosPlaybackData(
    string GroupId,
    string PlaybackState,
    long? PositionMillis,
    bool? CanSkip,
    bool? CanSkipBack,
    bool? CanPause,
    SonosCurrentItem? CurrentItem,
    string? StreamInfo,
    int Volume,
    bool Muted,
    bool VolumeFixed,
    bool? CanSeek = null,
    string? ItemId = null);

public interface ISonosPlaybackClient
{
    Task<IReadOnlyList<SonosGroup>> GetGroupsAsync(
        string accessToken,
        string householdId,
        CancellationToken cancellationToken);

    Task<SonosPlaybackData> GetPlaybackAsync(
        string accessToken,
        string groupId,
        CancellationToken cancellationToken);

    Task<SonosPlayerVolume> GetPlayerVolumeAsync(
        string accessToken,
        string playerId,
        CancellationToken cancellationToken);

    Task SetPlayerVolumeAsync(
        string accessToken,
        string playerId,
        int volume,
        CancellationToken cancellationToken);

    Task SetPlayerMuteAsync(
        string accessToken,
        string playerId,
        bool muted,
        CancellationToken cancellationToken);

    Task SeekAsync(
        string accessToken,
        string groupId,
        int positionMillis,
        string? itemId,
        CancellationToken cancellationToken);

    Task SetGroupVolumeAsync(
        string accessToken,
        string groupId,
        int volume,
        CancellationToken cancellationToken);

    Task SetGroupMuteAsync(
        string accessToken,
        string groupId,
        bool muted,
        CancellationToken cancellationToken);

    Task PlayAsync(string accessToken, string groupId, CancellationToken cancellationToken);
    Task PauseAsync(string accessToken, string groupId, CancellationToken cancellationToken);
    Task SkipToNextTrackAsync(string accessToken, string groupId, CancellationToken cancellationToken);
    Task SkipToPreviousTrackAsync(string accessToken, string groupId, CancellationToken cancellationToken);
}

public sealed class SonosControlApiException(
    HttpStatusCode statusCode,
    Exception? innerException = null,
    RetryConditionHeaderValue? retryAfter = null)
    : Exception($"Sonos Control API returned HTTP {(int)statusCode}.", innerException)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
    public RetryConditionHeaderValue? RetryAfter { get; } = retryAfter;
}

public sealed class SonosPlaybackClient(HttpClient httpClient) : ISonosPlaybackClient
{
    public async Task<IReadOnlyList<SonosGroup>> GetGroupsAsync(
        string accessToken,
        string householdId,
        CancellationToken cancellationToken)
    {
        var result = await GetAsync<GroupsResponse>(
            accessToken,
            CreateUri("households", householdId, "groups"),
            cancellationToken);
        if (result.Groups is null
            || result.Groups.Any(group =>
                string.IsNullOrWhiteSpace(group.Id)
                || string.IsNullOrWhiteSpace(group.Name)))
        {
            throw new InvalidDataException("Sonos returned an invalid group list.");
        }

        var players = result.Players ?? [];
        return result.Groups
            .Select(group => new SonosGroup(
                group.Id!,
                group.Name!,
                group.PlaybackState,
                group.PlayerIds ?? [],
                players
                    .Where(player => player.Id is not null
                        && group.PlayerIds?.Contains(player.Id, StringComparer.Ordinal) == true
                        && !string.IsNullOrWhiteSpace(player.Name))
                    .Select(player => new SonosPlayer(player.Id!, player.Name!))
                    .ToArray()))
            .ToArray();
    }

    public async Task<SonosPlayerVolume> GetPlayerVolumeAsync(
        string accessToken,
        string playerId,
        CancellationToken cancellationToken)
    {
        var volume = await GetAsync<GroupVolumeResponse>(
            accessToken,
            CreateUri("players", playerId, "playerVolume"),
            cancellationToken);
        if (volume.Volume is null or < 0 or > 100 || volume.Muted is null || volume.Fixed is null)
        {
            throw new InvalidDataException("Sonos returned invalid player volume data.");
        }

        return new SonosPlayerVolume(volume.Volume.Value, volume.Muted.Value, volume.Fixed.Value);
    }

    public async Task<SonosPlaybackData> GetPlaybackAsync(
        string accessToken,
        string groupId,
        CancellationToken cancellationToken)
    {
        var playbackTask = GetAsync<PlaybackStatusResponse>(
            accessToken,
            CreateUri("groups", groupId, "playback"),
            cancellationToken);
        var metadataTask = GetAsync<MetadataStatusResponse>(
            accessToken,
            CreateUri("groups", groupId, "playbackMetadata"),
            cancellationToken);
        var volumeTask = GetAsync<GroupVolumeResponse>(
            accessToken,
            CreateUri("groups", groupId, "groupVolume"),
            cancellationToken);
        await Task.WhenAll(playbackTask, metadataTask, volumeTask);

        var playback = await playbackTask;
        var metadata = await metadataTask;
        var volume = await volumeTask;
        if (string.IsNullOrWhiteSpace(playback.PlaybackState)
            || volume.Volume is null or < 0 or > 100
            || volume.Muted is null
            || volume.Fixed is null)
        {
            throw new InvalidDataException("Sonos returned invalid playback or group volume data.");
        }

        var track = metadata.CurrentItem?.Track;
        return new SonosPlaybackData(
            groupId,
            playback.PlaybackState,
            playback.PositionMillis,
            playback.AvailablePlaybackActions?.CanSkip,
            playback.AvailablePlaybackActions?.CanSkipBack,
            playback.AvailablePlaybackActions?.CanPause,
            track is null && metadata.Container is null
                ? null
                : new SonosCurrentItem(
                    track?.Name ?? metadata.Container?.Name,
                    track?.Artist?.Name,
                    track?.Album?.Name,
                    track?.ImageUrl ?? track?.Album?.ImageUrl ?? metadata.Container?.ImageUrl,
                    track?.Service?.Name ?? metadata.Container?.Service?.Name,
                    track?.DurationMillis),
            metadata.StreamInfo,
            volume.Volume.Value,
            volume.Muted.Value,
            volume.Fixed.Value,
            playback.AvailablePlaybackActions?.CanSeek,
            playback.ItemId);
    }

    public Task SeekAsync(
        string accessToken,
        string groupId,
        int positionMillis,
        string? itemId,
        CancellationToken cancellationToken) =>
        SendCommandAsync(
            accessToken,
            CreateUri("groups", groupId, "playback", "seek"),
            itemId is null ? new { positionMillis } : (object)new { positionMillis, itemId },
            cancellationToken);

    public Task SetGroupVolumeAsync(
        string accessToken,
        string groupId,
        int volume,
        CancellationToken cancellationToken) =>
        SendCommandAsync(
            accessToken,
            CreateUri("groups", groupId, "groupVolume"),
            new { volume },
            cancellationToken);

    public Task SetPlayerVolumeAsync(
        string accessToken,
        string playerId,
        int volume,
        CancellationToken cancellationToken) =>
        SendCommandAsync(
            accessToken,
            CreateUri("players", playerId, "playerVolume"),
            new { volume },
            cancellationToken);

    public Task SetPlayerMuteAsync(
        string accessToken,
        string playerId,
        bool muted,
        CancellationToken cancellationToken) =>
        SendCommandAsync(
            accessToken,
            CreateUri("players", playerId, "playerVolume", "mute"),
            new { muted },
            cancellationToken);

    public Task SetGroupMuteAsync(
        string accessToken,
        string groupId,
        bool muted,
        CancellationToken cancellationToken) =>
        SendCommandAsync(
            accessToken,
            CreateUri("groups", groupId, "groupVolume", "mute"),
            new { muted },
            cancellationToken);

    public Task PlayAsync(string accessToken, string groupId, CancellationToken cancellationToken) =>
        SendEmptyCommandAsync(accessToken, CreateUri("groups", groupId, "playback", "play"), cancellationToken);

    public Task PauseAsync(string accessToken, string groupId, CancellationToken cancellationToken) =>
        SendEmptyCommandAsync(accessToken, CreateUri("groups", groupId, "playback", "pause"), cancellationToken);

    public Task SkipToNextTrackAsync(
        string accessToken,
        string groupId,
        CancellationToken cancellationToken) =>
        SendEmptyCommandAsync(
            accessToken,
            CreateUri("groups", groupId, "playback", "skipToNextTrack"),
            cancellationToken);

    public Task SkipToPreviousTrackAsync(
        string accessToken,
        string groupId,
        CancellationToken cancellationToken) =>
        SendEmptyCommandAsync(
            accessToken,
            CreateUri("groups", groupId, "playback", "skipToPreviousTrack"),
            cancellationToken);

    private async Task<T> GetAsync<T>(
        string accessToken,
        Uri requestUri,
        CancellationToken cancellationToken)
        where T : class
    {
        using var request = CreateRequest(HttpMethod.Get, requestUri, accessToken);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        EnsureSuccess(response);

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
            ?? throw new InvalidDataException("Sonos returned an empty response.");
    }

    private Task SendEmptyCommandAsync(
        string accessToken,
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        var content = new ByteArrayContent([]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return SendCommandAsync(accessToken, requestUri, content, cancellationToken);
    }

    private Task SendCommandAsync(
        string accessToken,
        Uri requestUri,
        object body,
        CancellationToken cancellationToken) =>
        SendCommandAsync(accessToken, requestUri, JsonContent.Create(body), cancellationToken);

    private async Task SendCommandAsync(
        string accessToken,
        Uri requestUri,
        HttpContent content,
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Post, requestUri, accessToken);
        request.Content = content;
        using var response = await httpClient.SendAsync(request, cancellationToken);
        EnsureSuccess(response);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri requestUri, string accessToken)
    {
        var request = new HttpRequestMessage(method, requestUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.UserAgent.ParseAdd("OfficeSonosController/1.0");
        return request;
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new SonosControlApiException(
                response.StatusCode,
                retryAfter: response.Headers.RetryAfter);
        }
    }

    private static Uri CreateUri(params string[] pathSegments) =>
        new($"https://api.ws.sonos.com/control/api/v1/{string.Join("/", pathSegments.Select(Uri.EscapeDataString))}");

    private sealed record GroupsResponse(
        [property: JsonPropertyName("groups")] IReadOnlyList<GroupResponse>? Groups,
        [property: JsonPropertyName("players")] IReadOnlyList<PlayerResponse>? Players);

    private sealed record PlayerResponse(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name);

    private sealed record GroupResponse(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("playbackState")] string? PlaybackState,
        [property: JsonPropertyName("playerIds")] IReadOnlyList<string>? PlayerIds);

    private sealed record PlaybackStatusResponse(
        [property: JsonPropertyName("playbackState")] string? PlaybackState,
        [property: JsonPropertyName("positionMillis")] long? PositionMillis,
        [property: JsonPropertyName("itemId")] string? ItemId,
        [property: JsonPropertyName("availablePlaybackActions")] AvailablePlaybackActionsResponse? AvailablePlaybackActions);

    private sealed record AvailablePlaybackActionsResponse(
        [property: JsonPropertyName("canSkip")] bool? CanSkip,
        [property: JsonPropertyName("canSkipBack")] bool? CanSkipBack,
        [property: JsonPropertyName("canPause")] bool? CanPause,
        [property: JsonPropertyName("canSeek")] bool? CanSeek);

    private sealed record MetadataStatusResponse(
        [property: JsonPropertyName("container")] ContainerResponse? Container,
        [property: JsonPropertyName("currentItem")] ItemResponse? CurrentItem,
        [property: JsonPropertyName("streamInfo")] string? StreamInfo);

    private sealed record ContainerResponse(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("imageUrl")] string? ImageUrl,
        [property: JsonPropertyName("service")] ServiceResponse? Service);

    private sealed record ItemResponse(
        [property: JsonPropertyName("track")] TrackResponse? Track);

    private sealed record TrackResponse(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("imageUrl")] string? ImageUrl,
        [property: JsonPropertyName("durationMillis")] int? DurationMillis,
        [property: JsonPropertyName("artist")] NamedObjectResponse? Artist,
        [property: JsonPropertyName("album")] AlbumResponse? Album,
        [property: JsonPropertyName("service")] ServiceResponse? Service);

    private sealed record AlbumResponse(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("imageUrl")] string? ImageUrl);

    private sealed record NamedObjectResponse(
        [property: JsonPropertyName("name")] string? Name);

    private sealed record ServiceResponse(
        [property: JsonPropertyName("name")] string? Name);

    private sealed record GroupVolumeResponse(
        [property: JsonPropertyName("volume")] int? Volume,
        [property: JsonPropertyName("muted")] bool? Muted,
        [property: JsonPropertyName("fixed")] bool? Fixed);
}
