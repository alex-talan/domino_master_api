using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Domino;

namespace Infrastructure.Domino;

/// <summary>HTTP client for the four seats of one game; endpoints are in seat order (p0..p3).</summary>
public sealed class PlayerHttpClient(HttpClient httpClient, IReadOnlyList<string> playerEndpoints) : IPlayerClient
{
    // Strict reading: no numbers from strings, property names exactly as in the contract.
    private static readonly JsonSerializerOptions ResponseSerializerOptions = new();

    public async Task<PlayerPlayResponse> RequestPlayAsync(int playerIndex, PlayerPlayRequest request, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await PostAsync(playerIndex, "play", new PlayerPlayPayload(request), cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        PlayerPlayResponsePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PlayerPlayResponsePayload>(body, ResponseSerializerOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidPlayerResponseException(
                $"The player returned an invalid play response: {exception.Message}", exception);
        }

        return payload is null
            ? throw new InvalidPlayerResponseException("The player returned an empty play response.")
            : new PlayerPlayResponse(payload.Tile, payload.Position);
    }

    public async Task SendGameEndAsync(int playerIndex, GameEndNotification notification, CancellationToken cancellationToken)
    {
        using HttpResponseMessage _ = await PostAsync(playerIndex, "end", new GameEndPayload(
            notification.Win, notification.YourTiles, notification.GameId, notification.Turn,
            notification.Player, notification.Reason, notification.WinningTeam), cancellationToken);
    }

    private async Task<HttpResponseMessage> PostAsync(int playerIndex, string path, object payload, CancellationToken cancellationToken)
    {
        if (playerIndex < 0 || playerIndex >= playerEndpoints.Count)
        {
            throw new InvalidOperationException($"No endpoint is configured for player {playerIndex}.");
        }

        HttpResponseMessage response = await httpClient.PostAsJsonAsync(
            $"{playerEndpoints[playerIndex].TrimEnd('/')}/{path}",
            payload,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            int statusCode = (int)response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"Player {playerIndex} returned HTTP {statusCode}.");
        }

        return response;
    }

    private sealed record PlayerPlayPayload(
        [property: JsonPropertyName("table")] IReadOnlyList<int> Table,
        [property: JsonPropertyName("head")] int? Head,
        [property: JsonPropertyName("tail")] int? Tail,
        [property: JsonPropertyName("p0")] IReadOnlyList<int>? Player0,
        [property: JsonPropertyName("p1")] IReadOnlyList<int>? Player1,
        [property: JsonPropertyName("p2")] IReadOnlyList<int>? Player2,
        [property: JsonPropertyName("p3")] IReadOnlyList<int>? Player3,
        [property: JsonPropertyName("to_play")] string ToPlay,
        [property: JsonPropertyName("your_tiles")] IReadOnlyList<int> YourTiles,
        [property: JsonPropertyName("game_id")] Guid GameId,
        [property: JsonPropertyName("turn")] int Turn)
    {
        public PlayerPlayPayload(PlayerPlayRequest request)
            : this(request.Table, request.Head, request.Tail, request.Player0, request.Player1, request.Player2, request.Player3, request.ToPlay, request.YourTiles, request.GameId, request.Turn)
        {
        }
    }

    private sealed record GameEndPayload(
        [property: JsonPropertyName("win")] bool Win,
        [property: JsonPropertyName("your_tiles")] IReadOnlyList<int> YourTiles,
        [property: JsonPropertyName("game_id")] Guid GameId,
        [property: JsonPropertyName("turn")] int Turn,
        [property: JsonPropertyName("player")] string Player,
        [property: JsonPropertyName("reason")] string Reason,
        [property: JsonPropertyName("winning_team")] string? WinningTeam);

    private sealed class PlayerPlayResponsePayload
    {
        [JsonRequired]
        [JsonPropertyName("tile")]
        public int Tile { get; init; }

        [JsonPropertyName("position")]
        public string? Position { get; init; }
    }
}

public sealed class PlayerHttpClientFactory(IHttpClientFactory httpClientFactory) : IPlayerClientFactory
{
    public const string HttpClientName = "domino-players";

    public IPlayerClient Create(IReadOnlyList<string> playerEndpoints) =>
        new PlayerHttpClient(httpClientFactory.CreateClient(HttpClientName), playerEndpoints.ToArray());
}
