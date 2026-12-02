# DOMINO project - Domino Master API

An in-memory Master API that coordinates a four-player partnership Domino game. Team0 consists of `p0` and `p2`; Team1 consists of `p1` and `p3`. The Master API deals the complete double-six set, sends turn state to players, validates plays, disqualifies cheating or unavailable players, detects blocked games, and notifies players when the game ends.

## Requirements

- .NET 10 SDK
- Four player APIs reachable by HTTP

The application intentionally has no persistence in this version. Restarting the process clears the active game.

## Player API contract

Configure four player base URLs in `src/WebApi/appsettings.json`. The Master API calls the corresponding URL with these routes.

Player APIs are stateless. The Master API no longer calls a `/tiles` endpoint. Tile values are indexes into the known double-six list, from `0` through `27`.

### `POST /play`

The request contains the current table, the played-tile history for each player, the player whose turn it is, and that player's current tiles. A player responds with a tile index and `head` or `tail` when the table is non-empty. A player that cannot play responds with `tile: -1`.

```json
{
  "game_id": "f47ac10b-58cc-4372-a567-0e02b2c3d479",
  "turn": 3,
  "table": [20, 5],
  "head": 3,
  "tail": 0,
  "p0": [20],
  "p1": [5],
  "p2": [],
  "p3": [],
  "to_play": "p2",
  "your_tiles": [25, 8, 1, 16, 27, 4, 12]
}
```

```json
{
  "tile": 5,
  "position": "tail"
}
```

### `POST /end`

```json
{
  "game_id": "f47ac10b-58cc-4372-a567-0e02b2c3d479",
  "turn": 25,
  "win": false,
  "your_tiles": [0, 14, 19],
  "player": "p2",
  "reason": "blocked",
  "winning_team": "Team1"
}
```

`win` is true for each non-disqualified member of the winning team. `your_tiles` contains the recipient's remaining tiles at game end. It is empty for the player who finishes their hand, but their winning teammate may still hold tiles. Blocked-game winners retain their remaining tiles. `player` is the recipient's seat, `reason` is `domino`, `blocked`, `forfeit` or `no_contest`, and `winning_team` is `Team0`, `Team1` or null.

A `/play` response must be JSON with an integer `tile` and, on a non-empty table, `position` exactly `head` or `tail` (lowercase). A missing `tile`, a string tile, a numeric or differently cased position, or a body that is not JSON disqualifies the player with a reason naming the problem.

Player callback timeouts and transport failures disqualify the affected player. Disqualified players are represented as `null` in later play state and do not receive the final notification.

## Batches

`POST /start` runs a batch **synchronously**: the response is sent after every game, final notification and output file is complete.

| Input | Meaning |
|---|---|
| `games` (query, default 1) | Number of deals. |
| `seed` (query, optional, ≥ 0) | Reproducible deals: game *i* is dealt from a seed derived from (`seed`, *i*). |
| `mirrored` (query, default false) | Every deal is played twice, the second time with the teams' endpoints swapped (`[e1, e0, e3, e2]`) and the same hands per seat. A mirrored batch plays `2 × games` games. |
| `{"player_endpoints": [4 URLs]}` (optional body) | Endpoints for this batch only. Hosts must be listed in `Domino:AllowedPlayerHosts` (default `localhost`, `127.0.0.1`). |

Responses: `202` with a summary (`games_played`, `mirrored`, `seed`, `wins`, `no_contest`, `game_ids`); `400` for invalid input; `409` while another batch runs; `504` when the batch exceeds `Domino:BatchTimeoutSeconds` (no statistics are written then).

A client disconnect does **not** cancel the batch. Use a client timeout of at least `Domino:BatchTimeoutSeconds` plus a margin (default 3600 s), for example:

```bash
curl --max-time 3700 -X POST "http://localhost:7000/start?games=100&seed=42"
```

```powershell
Invoke-WebRequest -Method Post -Uri "http://localhost:7000/start?games=100" -TimeoutSec 3700
```

### Output files (current working directory unless configured)

- `output.log`: overwritten after each completed batch with the wins per team, and a `No contest: N games` line. In mirrored mode the wins are credited to endpoint pairs: `Pair A (endpoints 0 and 2)` and `Pair B (endpoints 1 and 3)`. Forfeits count for the winning team; games without an eligible winner count only as no contest.
- `games.log` (`Domino:GameLogPath`): every turn and final result of every game of the last batch, in readable form. It is truncated when a batch starts.
- Game records (`Domino:GameRecordPath`, disabled by default): one `domino_game_record_v1` JSON object per game (deal, every turn with the ends before and after, outcome). The schema is in `docs/specs/domino-master.md`, Step 6.

```text
Team0 (Player1 and Player3) wins 70 games
Team1 (Player2 and Player4) wins 29 games
No contest: 1 games
```

Player1 through Player4 correspond to protocol players p0 through p3. The Master assigns a UUID `game_id` at game start. `turn` starts at 1 and increments before each requested play, including passes, rejected moves, and timeouts. Skipped disqualified players do not consume a turn. Both `/play` and `/end` include these fields; `/end` uses the last requested turn number. This version does not implement player subscription or sessions.

## Game rules

- The 28 known tiles are shuffled and dealt as seven tiles per player.
- The complete hand containing `[6|6]` (tile index `27`) is swapped with `p0`'s hand if necessary. `p0` starts and must play `[6|6]` on the empty table.
- Team0 is `p0`/`p2`; Team1 is `p1`/`p3`. Turn order is `p0`, `p1`, `p2`, `p3`.
- A tile must belong to the responding player's hand.
- On a non-empty table, the selected position must match the tile.
- Passing while holding a playable tile is cheating and disqualifies the player.
- If `p0` is disqualified before the opening `[6|6]` is on the table (timeout, transport or HTTP error, invalid response, wrong tile or a pass), Team0 forfeits: the game ends immediately, Team1 wins, and no other player is asked to play.
- Four consecutive valid passes block the game.
- In a normal game, the player who plays their last tile wins for their team.
- In a blocked game, compare only the remaining pip totals of the player who placed the last tile (the blocker) and the player in the next seat to their right, wrapping from `p3` to `p0`. This is always the fixed next seat, even if it is disqualified. The lower total wins for their team; a tie awards the win to the blocker's team. Teammate totals are not added.
- Disqualification remains individual. Disqualified players cannot win or receive final callbacks. If one blocked-game contender is disqualified, the other wins; if both are disqualified, no winner is declared.

## Configuration

```json
{
  "Domino": {
    "PlayerEndpoints": [
      "http://localhost:5001",
      "http://localhost:5002",
      "http://localhost:5003",
      "http://localhost:5004"
    ],
    "PlayerTimeoutSeconds": 10,
    "BatchTimeoutSeconds": 3600,
    "GameLogPath": "games.log",
    "GameRecordPath": "",
    "AllowedPlayerHosts": ["localhost", "127.0.0.1"]
  }
}
```

Environment variables use the standard double-underscore form, for example
`Domino__PlayerTimeoutSeconds`.

`PlayerTimeoutSeconds` is the per-call budget for every player callback; a player that exceeds it is disqualified. Players that call external services must answer within it with margin: the GenAI player's `TURN_TIMEOUT_SECONDS` should be at least 2 s lower (for example 7 s for the default 10 s), and its `MASTER_TIMEOUT_SECONDS` should be set to this value.

## Run and verify

```powershell
dotnet restore
dotnet build
dotnet test
dotnet run --project src/WebApi
```

OpenAPI is available in Development at `/openapi/v1.json`; health checks are
available at `/health`.

# Start the game 
```bash
curl --max-time 3700 -X POST http://localhost:7000/start
curl --max-time 3700 -X POST "http://localhost:7000/start?games=100"
curl --max-time 3700 -X POST "http://localhost:7000/start?games=50&seed=42&mirrored=true"
```