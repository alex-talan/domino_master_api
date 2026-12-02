namespace Application.Domino;

/// <summary>Batch statistics written to <c>output.log</c>.</summary>
/// <param name="Wins">Wins per team (Team0, Team1) or, when mirrored, per endpoint pair (A = endpoints 0 and 2, B = 1 and 3).</param>
/// <param name="NoContest">Games that ended without an eligible winner.</param>
/// <param name="Mirrored">True when wins are credited to endpoint pairs.</param>
public sealed record BatchStatistics(IReadOnlyList<int> Wins, int NoContest, bool Mirrored);

public interface IGameStatisticsWriter
{
    public Task WriteAsync(BatchStatistics statistics, CancellationToken cancellationToken);
}

/// <summary>Batch configuration supplied by the composition root.</summary>
public sealed record DominoBatchSettings(
    IReadOnlyList<string> PlayerEndpoints,
    TimeSpan BatchTimeout,
    IReadOnlyCollection<string> AllowedPlayerHosts);

/// <param name="Games">Number of deals.</param>
/// <param name="Seed">Optional batch seed for reproducible deals.</param>
/// <param name="Mirrored">Play every deal a second time with the teams' endpoints swapped.</param>
/// <param name="PlayerEndpoints">Optional per-batch override of the four seat endpoints.</param>
public sealed record DominoBatchRequest(int Games, long? Seed = null, bool Mirrored = false, IReadOnlyList<string>? PlayerEndpoints = null);

public sealed record DominoBatchResult(int GamesPlayed, bool Mirrored, long? Seed, IReadOnlyList<int> Wins, int NoContest, IReadOnlyList<Guid> GameIds);

/// <summary>Thrown when a batch exceeds the configured batch timeout.</summary>
public sealed class BatchTimeoutException(TimeSpan timeout)
    : Exception($"The batch did not complete within {timeout.TotalSeconds:0} seconds and was cancelled; no statistics were written.");

public sealed class DominoBatchService(
    IPlayerClientFactory playerClientFactory,
    IDominoRandomizer randomizer,
    IGameStatisticsWriter statisticsWriter,
    IGameLog gameLog,
    IGameRecordWriter recordWriter,
    DominoBatchSettings settings)
{
    private const int PlayerCount = 4;
    private const int TileCount = 28;
    private int running;

    public async Task<DominoBatchResult> StartAsync(DominoBatchRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Games, 1);
        if (request.Seed is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Seed, "The seed must be zero or positive.");
        }

        IReadOnlyList<string> endpoints = request.PlayerEndpoints is null
            ? settings.PlayerEndpoints
            : ValidateEndpoints(request.PlayerEndpoints);
        if (Interlocked.CompareExchange(ref running, 1, 0) != 0)
        {
            throw new InvalidOperationException("A game batch is already running.");
        }

        try
        {
            using CancellationTokenSource batchCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            batchCancellation.CancelAfter(settings.BatchTimeout);
            try
            {
                return await RunAsync(request, endpoints, batchCancellation.Token);
            }
            catch (OperationCanceledException) when (batchCancellation.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new BatchTimeoutException(settings.BatchTimeout);
            }
        }
        finally
        {
            Volatile.Write(ref running, 0);
        }
    }

    private async Task<DominoBatchResult> RunAsync(DominoBatchRequest request, IReadOnlyList<string> endpoints, CancellationToken cancellationToken)
    {
        gameLog.BeginBatch();
        recordWriter.BeginBatch();
        int[] wins = new int[2];
        int noContest = 0;
        List<Guid> gameIds = [];
        IReadOnlyList<string> swappedEndpoints = [endpoints[1], endpoints[0], endpoints[3], endpoints[2]];
        bool[] halves = request.Mirrored ? [false, true] : [false];
        for (int gameIndex = 0; gameIndex < request.Games; gameIndex++)
        {
            IDominoRandomizer dealer = request.Seed is { } seed ? SeededDominoRandomizer.ForGame(seed, gameIndex) : randomizer;
            FixedDealRandomizer deal = new(dealer.Shuffle(Enumerable.Range(0, TileCount).ToArray()));
            foreach (bool swapped in halves)
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<string> seatEndpoints = swapped ? swappedEndpoints : endpoints;
                TurnCollector turns = new();
                DominoGameService game = new(playerClientFactory.Create(seatEndpoints), deal, new CompositeGameEventSink(gameLog, turns));
                GameOutcome outcome = await game.StartAsync(cancellationToken);
                gameIds.Add(outcome.GameId);
                if (outcome.WinningTeam is { } team)
                {
                    // In the swapped half, pair A (configured endpoints 0 and 2) sits in Team1.
                    wins[swapped ? 1 - team : team]++;
                }
                else
                {
                    noContest++;
                }

                await recordWriter.WriteAsync(
                    new GameRecord(outcome.GameId, request.Seed, gameIndex, swapped, seatEndpoints, turns.Turns, outcome),
                    cancellationToken);
            }
        }

        await statisticsWriter.WriteAsync(new BatchStatistics(wins, noContest, request.Mirrored), cancellationToken);
        return new DominoBatchResult(gameIds.Count, request.Mirrored, request.Seed, wins, noContest, gameIds);
    }

    private IReadOnlyList<string> ValidateEndpoints(IReadOnlyList<string> endpoints)
    {
        if (endpoints.Count != PlayerCount)
        {
            throw new ArgumentException($"player_endpoints must contain exactly {PlayerCount} URLs.", nameof(endpoints));
        }

        foreach (string endpoint in endpoints)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            {
                throw new ArgumentException($"Player endpoint '{endpoint}' must be an absolute http or https URL.", nameof(endpoints));
            }

            if (!settings.AllowedPlayerHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Player endpoint host '{uri.Host}' is not listed in Domino:AllowedPlayerHosts.", nameof(endpoints));
            }
        }

        return endpoints.ToArray();
    }

    private sealed class TurnCollector : IGameEventSink
    {
        public List<TurnDecision> Turns { get; } = [];

        public void BeginGame()
        {
        }

        public void RecordTurn(TurnDecision decision) => Turns.Add(decision);

        public void RecordResult(PlayerGameResult result)
        {
        }
    }
}
