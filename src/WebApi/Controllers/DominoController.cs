using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Application.Domino;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebApi.Controllers;

[ApiController]
[Route("start")]
public sealed class DominoController(DominoBatchService batchService, IHostApplicationLifetime lifetime) : ControllerBase
{
    /// <summary>Runs a synchronous batch; the response is sent when every game is complete.</summary>
    [HttpPost]
    [ProducesResponseType<StartBatchHttpResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> StartGame(
        [FromQuery, Range(1, int.MaxValue)] int games = 1,
        [FromQuery, Range(0, long.MaxValue)] long? seed = null,
        [FromQuery] bool mirrored = false,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] StartBatchHttpRequest? body = null)
    {
        // Deliberately not bound to HttpContext.RequestAborted: a client disconnect must not abort the
        // batch. The batch is bounded by Domino:BatchTimeoutSeconds and stops on application shutdown.
        DominoBatchResult result = await batchService.StartAsync(
            new DominoBatchRequest(games, seed, mirrored, body?.PlayerEndpoints),
            lifetime.ApplicationStopping);
        return Accepted(new StartBatchHttpResponse(result.GamesPlayed, result.Mirrored, result.Seed, result.Wins, result.NoContest, result.GameIds));
    }
}

public sealed class StartBatchHttpRequest
{
    /// <summary>Optional per-batch override of the four seat endpoints (p0..p3).</summary>
    [JsonPropertyName("player_endpoints")]
    public string[]? PlayerEndpoints { get; init; }
}

public sealed record StartBatchHttpResponse(
    [property: JsonPropertyName("games_played")] int GamesPlayed,
    [property: JsonPropertyName("mirrored")] bool Mirrored,
    [property: JsonPropertyName("seed")] long? Seed,
    [property: JsonPropertyName("wins")] IReadOnlyList<int> Wins,
    [property: JsonPropertyName("no_contest")] int NoContest,
    [property: JsonPropertyName("game_ids")] IReadOnlyList<Guid> GameIds);
