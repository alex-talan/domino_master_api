namespace Application.Domino;

/// <summary>One line of the <c>domino_game_record_v1</c> file (domino-master.md, Step 6).</summary>
public sealed record GameRecord(
    Guid GameId,
    long? BatchSeed,
    int GameIndex,
    bool Mirrored,
    IReadOnlyList<string> Endpoints,
    IReadOnlyList<TurnDecision> Turns,
    GameOutcome Outcome);

public interface IGameRecordWriter
{
    public void BeginBatch();

    public Task WriteAsync(GameRecord record, CancellationToken cancellationToken);
}

public sealed class NullGameRecordWriter : IGameRecordWriter
{
    public static NullGameRecordWriter Instance { get; } = new();

    public void BeginBatch()
    {
    }

    public Task WriteAsync(GameRecord record, CancellationToken cancellationToken) => Task.CompletedTask;
}
