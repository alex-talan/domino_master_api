using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Domino;

namespace Infrastructure.Domino;

/// <summary>Writes <c>domino_game_record_v1</c> JSON Lines (domino-master.md, Step 6).</summary>
public sealed class JsonLinesGameRecordWriter(string outputPath) : IGameRecordWriter
{
    public const string Schema = "domino_game_record_v1";
    private readonly object synchronization = new();

    public void BeginBatch()
    {
        lock (synchronization)
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(outputPath, string.Empty);
        }
    }

    public Task WriteAsync(GameRecord record, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string line = JsonSerializer.Serialize(ToLine(record));
        lock (synchronization)
        {
            File.AppendAllText(outputPath, line + "\n");
        }

        return Task.CompletedTask;
    }

    private static RecordLine ToLine(GameRecord record)
    {
        GameOutcome outcome = record.Outcome;
        return new RecordLine(
            Schema,
            record.GameId,
            record.BatchSeed,
            record.GameIndex,
            record.Mirrored,
            record.Endpoints,
            outcome.InitialHands,
            record.Turns.Select(turn => new TurnLine(
                turn.Turn, turn.Player, turn.Tile, turn.Position, turn.Accepted, turn.Reason,
                turn.HeadBefore, turn.TailBefore, turn.HeadAfter, turn.TailAfter)).ToArray(),
            new OutcomeLine(
                outcome.Reason.ToWireName(),
                outcome.WinningTeam,
                outcome.Winners.Select(Seat).ToArray(),
                outcome.Blocker is { } blocker ? Seat(blocker) : null,
                outcome.BlockerPips,
                outcome.NextPlayerPips,
                outcome.Disqualified.Select(Seat).ToArray(),
                outcome.FinalHands));
    }

    private static string Seat(int playerIndex) => $"p{playerIndex}";

    private sealed record RecordLine(
        [property: JsonPropertyName("schema")] string Schema,
        [property: JsonPropertyName("game_id")] Guid GameId,
        [property: JsonPropertyName("batch_seed")] long? BatchSeed,
        [property: JsonPropertyName("game_index")] int GameIndex,
        [property: JsonPropertyName("mirrored")] bool Mirrored,
        [property: JsonPropertyName("endpoints")] IReadOnlyList<string> Endpoints,
        [property: JsonPropertyName("hands")] IReadOnlyList<IReadOnlyList<int>> Hands,
        [property: JsonPropertyName("turns")] IReadOnlyList<TurnLine> Turns,
        [property: JsonPropertyName("outcome")] OutcomeLine Outcome);

    private sealed record TurnLine(
        [property: JsonPropertyName("turn")] int Turn,
        [property: JsonPropertyName("player")] string Player,
        [property: JsonPropertyName("tile")] int? Tile,
        [property: JsonPropertyName("position")] string Position,
        [property: JsonPropertyName("accepted")] bool Accepted,
        [property: JsonPropertyName("reason")] string? Reason,
        [property: JsonPropertyName("head_before")] int? HeadBefore,
        [property: JsonPropertyName("tail_before")] int? TailBefore,
        [property: JsonPropertyName("head_after")] int? HeadAfter,
        [property: JsonPropertyName("tail_after")] int? TailAfter);

    private sealed record OutcomeLine(
        [property: JsonPropertyName("reason")] string Reason,
        [property: JsonPropertyName("winning_team")] int? WinningTeam,
        [property: JsonPropertyName("winners")] IReadOnlyList<string> Winners,
        [property: JsonPropertyName("blocker")] string? Blocker,
        [property: JsonPropertyName("blocker_pips")] int? BlockerPips,
        [property: JsonPropertyName("next_player_pips")] int? NextPlayerPips,
        [property: JsonPropertyName("disqualified")] IReadOnlyList<string> Disqualified,
        [property: JsonPropertyName("final_hands")] IReadOnlyList<IReadOnlyList<int>> FinalHands);
}
