using Application.Domino;

namespace Infrastructure.Domino;

public sealed class GameStatisticsWriter(string outputPath = "output.log") : IGameStatisticsWriter
{
    public Task WriteAsync(BatchStatistics statistics, CancellationToken cancellationToken)
    {
        List<string> lines = statistics.Mirrored
            ?
            [
                $"Pair A (endpoints 0 and 2) wins {statistics.Wins[0]} games",
                $"Pair B (endpoints 1 and 3) wins {statistics.Wins[1]} games"
            ]
            : statistics.Wins.Select((count, team) => $"Team{team} (Player{team + 1} and Player{team + 3}) wins {count} games").ToList();
        lines.Add($"No contest: {statistics.NoContest} games");
        return File.WriteAllLinesAsync(outputPath, lines, cancellationToken);
    }
}
