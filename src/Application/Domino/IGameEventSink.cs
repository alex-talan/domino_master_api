namespace Application.Domino;

public sealed record TurnDecision(
    Guid GameId,
    int Turn,
    string Player,
    int? Tile,
    string Position,
    bool Accepted,
    string? Reason,
    IReadOnlyList<int> Table,
    IReadOnlyList<int> PlayerTiles,
    int? HeadBefore = null,
    int? TailBefore = null,
    int? HeadAfter = null,
    int? TailAfter = null);

public sealed record PlayerGameResult(Guid GameId, int Turn, string Player, bool Win, bool Disqualified, IReadOnlyList<int> YourTiles);

public interface IGameEventSink
{
    public void BeginGame();

    public void RecordTurn(TurnDecision decision);

    public void RecordResult(PlayerGameResult result);
}

/// <summary>Batch-wide game log: <see cref="BeginBatch"/> resets it, games then append to it.</summary>
public interface IGameLog : IGameEventSink
{
    public void BeginBatch();
}

/// <summary>Forwards every event to several sinks, in order.</summary>
public sealed class CompositeGameEventSink(params IGameEventSink[] sinks) : IGameEventSink
{
    public void BeginGame()
    {
        foreach (IGameEventSink sink in sinks)
        {
            sink.BeginGame();
        }
    }

    public void RecordTurn(TurnDecision decision)
    {
        foreach (IGameEventSink sink in sinks)
        {
            sink.RecordTurn(decision);
        }
    }

    public void RecordResult(PlayerGameResult result)
    {
        foreach (IGameEventSink sink in sinks)
        {
            sink.RecordResult(result);
        }
    }
}
