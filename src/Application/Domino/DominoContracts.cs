namespace Application.Domino;

public sealed record PlayerPlayRequest(
    IReadOnlyList<int> Table,
    int? Head,
    int? Tail,
    IReadOnlyList<int>? Player0,
    IReadOnlyList<int>? Player1,
    IReadOnlyList<int>? Player2,
    IReadOnlyList<int>? Player3,
    string ToPlay,
    IReadOnlyList<int> YourTiles,
    Guid GameId,
    int Turn);

public sealed record PlayerPlayResponse(int Tile, string? Position);

public sealed record GameEndNotification(
    bool Win,
    IReadOnlyList<int> YourTiles,
    Guid GameId,
    int Turn,
    string Player,
    string Reason,
    string? WinningTeam);

public sealed record GameState(
    IReadOnlyList<int> Table,
    int? Head,
    int? Tail,
    IReadOnlyList<int>? Player0,
    IReadOnlyList<int>? Player1,
    IReadOnlyList<int>? Player2,
    IReadOnlyList<int>? Player3,
    string ToPlay,
    IReadOnlyList<int> YourTiles,
    Guid GameId,
    int Turn)
{
    public PlayerPlayRequest ToPlayerRequest() => new(Table, Head, Tail, Player0, Player1, Player2, Player3, ToPlay, YourTiles, GameId, Turn);
}

/// <summary>Calls the four seats of one game; seat <c>playerIndex</c> is <c>p{playerIndex}</c>.</summary>
public interface IPlayerClient
{
    public Task<PlayerPlayResponse> RequestPlayAsync(int playerIndex, PlayerPlayRequest request, CancellationToken cancellationToken);

    public Task SendGameEndAsync(int playerIndex, GameEndNotification notification, CancellationToken cancellationToken);
}

/// <summary>Creates a player client bound to four endpoints in seat order (p0..p3).</summary>
public interface IPlayerClientFactory
{
    public IPlayerClient Create(IReadOnlyList<string> playerEndpoints);
}

public interface IDominoRandomizer
{
    public IReadOnlyList<int> Shuffle(IReadOnlyList<int> values);
}

/// <summary>Thrown by a player client when a player's /play response cannot be parsed into a valid move.</summary>
public sealed class InvalidPlayerResponseException(string message, Exception? innerException = null) : Exception(message, innerException);
