using Domain.Domino;

namespace Application.Domino;

public sealed class DominoGameService(IPlayerClient playerClient, IDominoRandomizer randomizer, IGameEventSink eventSink)
{
    private const int PlayerCount = 4;
    private const int TilesPerPlayer = 7;
    private static readonly int DoubleSixTile = DominoTile.All.ToList().IndexOf(new DominoTile(6, 6));
    private readonly object synchronization = new();
    private readonly List<int>[] hands = [[], [], [], []];
    private readonly List<int>[] playedTiles = [[], [], [], []];
    private readonly List<int> table = [];
    private readonly bool[] disqualified = new bool[PlayerCount];
    private IReadOnlyList<IReadOnlyList<int>> initialHands = [];
    private Guid gameId;
    private int turn;
    private int lastPlayerToPlay;
    private int? head;
    private int? tail;
    private bool started;
    private bool ended;
    private GameOutcome? outcome;

    public async Task<GameOutcome> StartAsync(CancellationToken cancellationToken)
    {
        lock (synchronization)
        {
            if (started)
            {
                throw new InvalidOperationException("The game has already started.");
            }

            eventSink.BeginGame();
            started = true;
            gameId = Guid.NewGuid();
        }

        IReadOnlyList<int> shuffledTiles = randomizer.Shuffle(Enumerable.Range(0, DominoTile.All.Count).ToArray());
        for (int playerIndex = 0; playerIndex < PlayerCount; playerIndex++)
        {
            hands[playerIndex].AddRange(shuffledTiles.Skip(playerIndex * TilesPerPlayer).Take(TilesPerPlayer));
        }

        int doubleSixPlayer = Array.FindIndex(hands, hand => hand.Contains(DoubleSixTile));
        (hands[0], hands[doubleSixPlayer]) = (hands[doubleSixPlayer], hands[0]);
        initialHands = hands.Select(hand => (IReadOnlyList<int>)hand.ToArray()).ToArray();

        int consecutivePasses = 0;
        int currentPlayer = 0;
        while (!ended)
        {
            if (disqualified.All(value => value))
            {
                await EndGameAsync(GameEndReason.NoContest, null, cancellationToken);
                break;
            }

            if (table.Count == 0 && disqualified[0])
            {
                // Only p0 holds [6|6]; without the opening nobody can play, so p0's team forfeits.
                await EndGameAsync(GameEndReason.Forfeit, 1, cancellationToken);
                break;
            }

            if (disqualified[currentPlayer])
            {
                currentPlayer = NextPlayer(currentPlayer);
                continue;
            }

            turn++;
            GameState state = BuildState(currentPlayer);
            PlayerPlayResponse response;
            try
            {
                response = await playerClient.RequestPlayAsync(currentPlayer, state.ToPlayerRequest(), cancellationToken);
            }
            catch (Exception exception) when (IsPlayerFailure(exception, cancellationToken))
            {
                RecordTurn(state, null, false, exception is InvalidPlayerResponseException ? exception.Message : "player_failure");
                Disqualify(currentPlayer);
                currentPlayer = NextPlayer(currentPlayer);
                continue;
            }

            if (response.Tile == -1)
            {
                if (HasPlayableTile(currentPlayer))
                {
                    RecordTurn(state, response, false, "A player passed while holding a playable tile.");
                    Disqualify(currentPlayer);
                    currentPlayer = NextPlayer(currentPlayer);
                    continue;
                }

                playedTiles[currentPlayer].Add(-1);
                RecordTurn(state, response, true, null);
                consecutivePasses++;
                if (consecutivePasses == PlayerCount)
                {
                    await EndBlockedGameAsync(cancellationToken);
                    break;
                }

                currentPlayer = NextPlayer(currentPlayer);
                continue;
            }

            if (!TryPlay(currentPlayer, response, out string? invalidReason))
            {
                RecordTurn(state, response, false, invalidReason);
                Disqualify(currentPlayer);
                currentPlayer = NextPlayer(currentPlayer);
                continue;
            }

            RecordTurn(state, response, true, null);
            lastPlayerToPlay = currentPlayer;
            consecutivePasses = 0;
            if (hands[currentPlayer].Count == 0)
            {
                await EndGameAsync(GameEndReason.Domino, currentPlayer % 2, cancellationToken);
                break;
            }

            currentPlayer = NextPlayer(currentPlayer);
        }

        return outcome!;
    }

    private GameState BuildState(int currentPlayer) => new(
        table.ToArray(),
        head,
        tail,
        GetPlayerTiles(0),
        GetPlayerTiles(1),
        GetPlayerTiles(2),
        GetPlayerTiles(3),
        $"p{currentPlayer}",
        hands[currentPlayer].ToArray(),
        gameId,
        turn);

    private void RecordTurn(GameState state, PlayerPlayResponse? response, bool accepted, string? reason) =>
        eventSink.RecordTurn(new TurnDecision(
            state.GameId, state.Turn, state.ToPlay, response?.Tile, response?.Position ?? string.Empty, accepted, reason, state.Table, state.YourTiles,
            state.Head, state.Tail, head, tail));

    private IReadOnlyList<int>? GetPlayerTiles(int playerIndex) => disqualified[playerIndex] ? null : playedTiles[playerIndex].ToArray();

    private bool TryPlay(int playerIndex, PlayerPlayResponse response, out string? invalidReason)
    {
        invalidReason = null;
        if (response.Tile < 0 || response.Tile >= DominoTile.All.Count || !hands[playerIndex].Contains(response.Tile))
        {
            invalidReason = "The player attempted to play a tile that is not in their hand.";
            return false;
        }

        DominoTile tile = DominoTile.All[response.Tile];
        if (table.Count == 0)
        {
            if (response.Tile != DoubleSixTile)
            {
                invalidReason = "The opening tile must be [6|6].";
                return false;
            }

            table.Add(response.Tile);
            head = tile.First;
            tail = tile.Second;
        }
        else if (ParsePosition(response.Position) is not { } position)
        {
            invalidReason = "A play on a non-empty table must specify position \"head\" or \"tail\".";
            return false;
        }
        else if (position == DominoPosition.Head && !tile.Contains(head!.Value))
        {
            invalidReason = "The tile does not match the table head.";
            return false;
        }
        else if (position == DominoPosition.Tail && !tile.Contains(tail!.Value))
        {
            invalidReason = "The tile does not match the table tail.";
            return false;
        }
        else if (position == DominoPosition.Head)
        {
            int currentHead = head!.Value;
            table.Insert(0, response.Tile);
            head = tile.OtherSide(currentHead);
        }
        else
        {
            int currentTail = tail!.Value;
            table.Add(response.Tile);
            tail = tile.OtherSide(currentTail);
        }

        hands[playerIndex].Remove(response.Tile);
        playedTiles[playerIndex].Add(response.Tile);
        return true;
    }

    // Exact, lowercase protocol values only (domino-master.md, Step 5).
    private static DominoPosition? ParsePosition(string? position) => position switch
    {
        "head" => DominoPosition.Head,
        "tail" => DominoPosition.Tail,
        _ => null
    };

    private bool HasPlayableTile(int playerIndex) => table.Count == 0 || hands[playerIndex].Any(tileIndex => DominoTile.All[tileIndex].Contains(head!.Value) || DominoTile.All[tileIndex].Contains(tail!.Value));

    private async Task EndBlockedGameAsync(CancellationToken cancellationToken)
    {
        // The comparison uses the fixed next seat, even when it is disqualified.
        int nextPlayer = NextPlayer(lastPlayerToPlay);
        int blockerScore = Pips(lastPlayerToPlay);
        int nextPlayerScore = Pips(nextPlayer);
        if (disqualified[lastPlayerToPlay] && disqualified[nextPlayer])
        {
            await EndGameAsync(GameEndReason.NoContest, null, cancellationToken, lastPlayerToPlay, blockerScore, nextPlayerScore);
            return;
        }

        int winner = disqualified[nextPlayer] || !disqualified[lastPlayerToPlay] && blockerScore <= nextPlayerScore
            ? lastPlayerToPlay
            : nextPlayer;
        await EndGameAsync(GameEndReason.Blocked, winner % 2, cancellationToken, lastPlayerToPlay, blockerScore, nextPlayerScore);
    }

    private int Pips(int playerIndex) => hands[playerIndex].Sum(tileIndex => DominoTile.All[tileIndex].Points);

    private async Task EndGameAsync(
        GameEndReason reason,
        int? winningTeam,
        CancellationToken cancellationToken,
        int? blocker = null,
        int? blockerPips = null,
        int? nextPlayerPips = null)
    {
        ended = true;
        HashSet<int> winners = winningTeam is { } team
            ? Enumerable.Range(0, PlayerCount).Where(index => index % 2 == team && !disqualified[index]).ToHashSet()
            : [];
        if (winners.Count == 0)
        {
            reason = GameEndReason.NoContest;
            winningTeam = null;
        }

        outcome = new GameOutcome(
            gameId,
            reason,
            winningTeam,
            winners.Order().ToArray(),
            blocker,
            blockerPips,
            nextPlayerPips,
            Enumerable.Range(0, PlayerCount).Where(index => disqualified[index]).ToArray(),
            initialHands,
            hands.Select(hand => (IReadOnlyList<int>)hand.ToArray()).ToArray());
        await NotifyResultsAsync(winners, cancellationToken);
    }

    private async Task NotifyResultsAsync(IReadOnlySet<int> winners, CancellationToken cancellationToken)
    {
        string reason = outcome!.Reason.ToWireName();
        string? winningTeam = outcome.WinningTeam is { } team ? $"Team{team}" : null;
        for (int playerIndex = 0; playerIndex < PlayerCount; playerIndex++)
        {
            eventSink.RecordResult(new PlayerGameResult(gameId, turn, $"p{playerIndex}", winners.Contains(playerIndex), disqualified[playerIndex], hands[playerIndex].ToArray()));
            if (disqualified[playerIndex])
            {
                continue;
            }

            try
            {
                await playerClient.SendGameEndAsync(
                    playerIndex,
                    new GameEndNotification(winners.Contains(playerIndex), hands[playerIndex].ToArray(), gameId, turn, $"p{playerIndex}", reason, winningTeam),
                    cancellationToken);
            }
            catch (Exception exception) when (IsPlayerFailure(exception, cancellationToken))
            {
                _ = exception;
            }
        }
    }

    private void Disqualify(int playerIndex) => disqualified[playerIndex] = true;

    private static bool IsPlayerFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException || exception is TimeoutException || exception is InvalidPlayerResponseException ||
        exception is TaskCanceledException && !cancellationToken.IsCancellationRequested;

    private static int NextPlayer(int playerIndex) => (playerIndex + 1) % PlayerCount;
}
