# Domino Master API — Functional Specification

## Objective

Implement a Master API responsible for orchestrating a four-player Domino game.

Players use fixed partnerships: `p0` and `p2` form **Team0**, while `p1` and
`p3` form **Team1**. A normal or blocked-game victory is awarded to the winning
player's team, not just that player.

The system consists of:
- one (1) Master API;
- four (4) Player APIs.

The Master API is responsible for:
- registering/identifying players;
- distributing tiles;
- managing turns;
- validating plays;
- detecting cheating;
- detecting blocked games;
- determining the winner;
- notifying players when the game ends.

## Step 1. Master application.

This is how we define the **tiles** of the game:

```csharp
public static readonly (int, int)[] Tiles =
[
    (0, 0), (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (0, 6),
    (1, 1), (1, 2), (1, 3), (1, 4), (1, 5), (1, 6),
    (2, 2), (2, 3), (2, 4), (2, 5), (2, 6),
    (3, 3), (3, 4), (3, 5), (3, 6),
    (4, 4), (4, 5), (4, 6),
    (5, 5), (5, 6),
    (6, 6)
];
```

This tile order **is known by ALL players**.

### Step 1.1: Prepare the game

The master application has a list of X endpoints (the addresses of all player APIs). In the next versions, we will implement a system to create player pools, championships, and more. For this version, we assume we have only 4 endpoints corresponding to the 4 player applications. These endpoints, for this version, will be configured in a configuration file.

The game will start once the master application receives a call to `POST /start` from an external API (it act as starting trigger).

## Step 2: Tile distribution

The master application will randomly distribute 7 tiles to each player (28 total = all tiles). The master application will keep these 4 lists in memory, because it will need them in every turn. 

After creating the four random hands, assign the complete hand containing
`[6|6]` (tile index `27`) to Player1 (`p0`) by swapping it with `p0`'s hand.
Do not move individual tiles between hands. The first player is therefore
always `p0`, and the opening tile must be `[6|6]`.

**Example**:
The master application must define the following lists:
```csharp
int[] player_1 = [3, 14, 27, 0, 7, 19, 11];
int[] player_2 = [25, 8, 1, 16, 22, 6, 12];
int[] player_3 = [9, 15, 10, 20, 13, 23, 18];
int[] player_4 = [2, 21, 17, 26, 4, 24, 5];
```

These lists contain only the indices of the tiles in the main list `Tiles`, that is well known by all players. For example, the following tiles are assigned to the first player:

- 3: (0,3)
- 14: (2,3)
- 27: (6,6)
- 0: (0,0)
- 7: (1,1)
- 19: (3,4)
- 11: (1,5)

## Step 3: The game

The master application starts the game by sending the state of the table to the first player (index=0):

```json
{
    "table": [],
    "head": null,
    "tail": null,
    "p0": [],
    "p1": [],
    "p2": [],
    "p3": [],
	"to_play": "p0",
    "your_tiles": [3, 14, 27, 0, 7, 19, 11]
}
```

This is the description of each field:
- The `table` field contains the list of played tiles.
- The `p0`, `p1`, `p2` and `p3` fields contain the list of tiles played by each player.
- `head` contains the available number at the **head** (front) of the table.
- `tail` contains the available number at the **tail** (back) of the table.
- `to_play` is the name of the player that must play in that turn (ex. `p1`. This example indicates that the current player has already played the tiles in the list `"p1"`).
- `your_tiles` is the set of tiles available to play
- `game_id` is a UUID assigned by the master application when the game starts. It
  identifies the game in logs; players use it only as diagnostic metadata.
- `turn` is a positive integer, starting at 1 for each game and incremented before
  every requested play (including passes, rejected moves and timeouts). Skipped
  disqualified players do not consume a turn.

The examples in this section omit `game_id` and `turn` for readability; the master
application always sends them. See **Step 5** for the complete contract.

**EXAMPLE**:
Imagine the following table: `[6, 21, 19]`. The tiles are `(0,6)`, `(3,6)`, `(3,4)`. If we reorder the tiles to represent a compatible domino sequence, we obtain this:

`(0,6)-(6,3)-(3,4)`

Thus, the 6 of the first tile is compatible with the 6 of the second tile, and the 3 of the second tile is compatible with the 3 of the third tile. In this scenario, the **head** of the table is 0 (the first number of the sequence), and the **tail** is 4 (the last number of the sequence).

In the first call to the first player, of course, no player has played yet, so all lists are empty and `head` and `tail` are `null`. The first player is always `p0` and the list of player's tiles contains 7 tiles (`your_tiles`).

To send this information to player 1, the master application calls the endpoint `POST /play` with the previous payload. The player will respond with the tile they want to place and its position (`head` or `tail`).

Example:

```json
{
    "tile": 27,
    "position": "tail"
}
```

The first player played the required opening tile `(6,6)`. The position is not relevant because the table is empty.

The game continues. The master application receives the play from player 1, performs some validations (we will see that later), and asks the second player to play:

```bash
POST /play
{
    "table": [27],
    "head": 6,
    "tail": 6,
    "p0": [27],
    "p1": [],
    "p2": [],
    "p3": [],
	"to_play": "p1",
    "your_tiles": [25, 8, 1, 16, 22, 6, 12]
}
```

Now player 2 (index=1) plays, sending the following response:

```json
{
    "tile": 6,
    "position": "tail"
}
```

Player 2 played the tile `(0,6)` at the back (`tail`).

The master application will validate the play according to the following rules:

- If the table is empty, only `[6|6]` is valid; its position is not relevant.
- If the table contains at least one tile, the position IS relevant, so the master application will verify whether the tile sent by the player contains the number assigned to the position they selected in the play. For this example, the player played the tile `(0,6)` at the tail. The tail of the game is 6 (`"tail":6`), and it is contained in the played tile, so the play is valid.

If the play is not validated, it is considered cheating, and the player is disqualified (e.g., `"p1": null`). The player 1 is no longer asked to play, and their tiles are (of course) out of play.

If the play is validated, the following payload is sent to the third player:

```bash
POST /play
{
    "table": [27, 6],
    "head": 6,
    "tail": 0,
    "p0": [27],
    "p1": [6],
    "p2": [],
    "p3": [],
	"to_play": "p2",
    "your_tiles": [9, 15, 10, 20, 13, 23, 18]
}
```

### Particular case: the player has no tile to play

Imagine that the third player cannot play at either the head or the **tail**. In that case, the player "passes" their turn by sending `-1` as the tile (the position is not relevant).

Example:

```json
{
    "tile": -1,
    "position": ""
}
```

In this case, the fourth player is called with the following payload (`head` and `tail` remain the same):

```bash
POST /play
{
    "table": [27, 6],
    "head": 6,
    "tail": 0,
    "p0": [27],
    "p1": [6],
    "p2": [-1],
    "p3": [],
	"to_play": "p3",
    "your_tiles": [2, 21, 17, 26, 4, 24, 5]
}
```

**Important**: if a player sends a `-1` play, but he actually can play, it is considered cheating, and he is automatically disqualified. 

### Subsequent rounds
If we follow the example, it is fourth player's turn, so imagine he plays this:
```json
{
    "tile": 2,
    "position": "tail"
}
```

Then, the first round is finished and the following call is sent to the first player:
```bash
POST /play
{
    "table": [27, 6, 2],
    "head": 6,
    "tail": 2,
    "p0": [27],
    "p1": [6],
    "p2": [-1],
    "p3": [2],
	"to_play": "p0",
	"your_tiles": [3, 14, 0, 7, 19, 11]
}
```
Note that now, Player1's tiles are updated: tile 27 (already played) has been removed.

And the game continues: it is now second player's turn. And so on...

### Particular case: player timeout
If a player API times out, that player is automatically disqualified.

### Particular case: the opening fails
If `p0` is disqualified before the table holds a tile (timeout, transport or HTTP
error, invalid response, or any tile other than `[6|6]`), nobody else can open the
game, because tile 27 is out of play. In that case `p0`'s team **forfeits**: the game
is over immediately, the other team (Team1: `p1` and `p3`) wins, and `p1`, `p2` and
`p3` are not asked to play. The final notifications follow the usual rules
(`p2` receives `win: false`; `p1` and `p3` receive `win: true`).

## Step 4: The end of the game

The game will end if one of the following events occurs:

### Blocked game

If none of the 4 players can play because they do not have tiles compatible with the head or the **tail** of the table, the game is blocked. The master application can verify this when 4 consecutive `-1` values are received from the players.

In that case, compare only the remaining pip totals of the player who placed
the last tile (the blocker) and the player to their right (the next seat).
Turn order is `p0`, `p1`, `p2`, `p3`, then `p0`, so a blocker at `p3` is compared
with `p0`. The lower total wins for their team. If the totals are equal, the
blocker's team wins. Ignore the other two hands; do not sum team totals.

The compared player is always the **fixed next seat** (`p0`→`p1`→`p2`→`p3`→`p0`),
even when that seat is disqualified. This differs from the *next active player*
(the next seat that is still asked to play), which players may use for their own
strategy. When the fixed next seat is disqualified, the blocker wins.

Example:

- Player 1's tiles: 16-(2,5), 24-(4,6). Total = 2+5+4+6 = 17 points
- Player 2's tiles: 6-(0,6), 7-(1,1). Total = 0+6+1+1 = 8 points
- Player 3's tiles: 3-(0,3). Total = 0+3 = 3 points
- Player 4's tiles: 20-(3,5). Total = 3+5 = 8 points

If Player1 (`p0`) blocked the table, compare their 17 points only with Player2
(`p1`), who has 8. Team1 (`p1` and `p3`) wins, even though `p2` has only 3 points.

The master application sends a final call to each non-disqualified player,
with `win` set to `true` for members of the winning team and `false` otherwise.
Disqualification remains individual: disqualified players cannot win and do
not receive final callbacks. If one contender is disqualified, the other wins;
if both are disqualified, no winner is declared.

Example:

```bash
POST /end
{
    "win": true
}
```

### A player finishes
The first player to play their last tile wins for their team. Both eligible
teammates receive `win: true`; members of the opposing team receive `win: false`.

## Step 5: Player HTTP contract

This section is the authoritative list of fields exchanged with player APIs.

### `POST /play` request

| Field | Type | Meaning |
|---|---|---|
| `game_id` | UUID string | Game identifier (diagnostic). |
| `turn` | integer ≥ 1 | Turn number within the game (diagnostic). |
| `table` | int[] | Played tile identifiers in spatial order, head first. |
| `head`, `tail` | int 0–6 or null | Exposed ends; both null on an empty table. |
| `p0`–`p3` | int[] or null | Chronological move history per player; -1 is a pass; null means disqualified. |
| `to_play` | `p0`–`p3` | Player being asked to play. |
| `your_tiles` | int[] | That player's authoritative remaining hand (1–7 tiles). |

### `POST /play` response

`{"tile": <int -1..27>, "position": "head" | "tail" | ""}`. `tile` is required and
must be a JSON integer (a string such as `"3"` is rejected). `position` must be
exactly `head` or `tail` (lowercase) for a tile on a non-empty table; it is ignored
for the opening and for a pass (`-1`). Any other response (missing `tile`, malformed
JSON, numeric or differently cased `position`) is an invalid move and disqualifies
the player with a reason that names the problem. Unknown response fields are ignored.

### `POST /end` request

| Field | Type | Meaning |
|---|---|---|
| `win` | bool | True when the recipient's team won. |
| `your_tiles` | int[] | The recipient's remaining hand at game end (0–7 tiles). |
| `game_id` | UUID string | Game identifier (diagnostic). |
| `turn` | integer ≥ 1 | Last requested turn number of the game. |
| `player` | `p0`–`p3` | The recipient's seat in this game. |
| `reason` | string | How the game ended: `domino` (a player emptied their hand), `blocked`, `forfeit` (`p0` failed the opening) or `no_contest` (no eligible winner). |
| `winning_team` | `Team0`, `Team1` or null | The winning team; null for `no_contest`. |

Players answer `/end` with HTTP 200; the response body is ignored.

### Forward compatibility

The master application never sends a field that is not listed in this section.
Every new field is first documented here and, as an optional field, in every player
specification (`domino-players.md`, `domino-genai-player.md`, and any other player
API) before the master application starts sending it. Players may therefore reject
unknown fields.

## Step 6: Batches, statistics and records

### `POST /start`

`POST /start` runs a batch of games **synchronously**: the HTTP response is sent
after every game, final notification and output file is complete.

| Input | Where | Meaning |
|---|---|---|
| `games` | query, integer ≥ 1, default 1 | Number of deals. |
| `seed` | query, integer ≥ 0, optional | Makes deals reproducible. Game *i* of the batch is dealt from a per-game seed derived deterministically from (`seed`, *i*). Without a seed, deals are random. |
| `mirrored` | query, boolean, default false | Plays every deal twice: first with the endpoints in configured order `[e0, e1, e2, e3]`, then with the teams' endpoints swapped `[e1, e0, e3, e2]`. Both games use the same four hands per seat (`p0` always holds `[6|6]` and opens). A mirrored batch therefore plays `2 × games` games. |
| `player_endpoints` | optional JSON body `{"player_endpoints": [4 URLs]}` | Overrides the configured endpoints for this batch only. Each URL must be an absolute `http`/`https` URL whose host is listed in `Domino:AllowedPlayerHosts` (default `localhost`, `127.0.0.1`). Without a body, the configured endpoints are used. |

Responses:

- `202 Accepted` with a JSON summary when the batch completes:
  `{"games_played": int, "mirrored": bool, "seed": int|null, "wins": [int, int], "no_contest": int, "game_ids": [uuid, ...]}`.
  `wins` is per team (`Team0`, `Team1`) or, in mirrored mode, per endpoint pair
  (pair A = configured endpoints 0 and 2, pair B = endpoints 1 and 3).
- `400` for invalid `games`, `seed` or endpoints.
- `409` when another batch is already running.
- `504` when the batch exceeds `Domino:BatchTimeoutSeconds` (default 3600). The
  batch is cancelled and no statistics are written.

The batch is **not** cancelled when the HTTP client disconnects: it runs to
completion (or to the batch timeout). Callers must therefore use a client timeout
of at least `Domino:BatchTimeoutSeconds` plus a margin, for example
`curl --max-time 3700` or `Invoke-WebRequest -TimeoutSec 3700`.

### Statistics (`output.log`)

After a completed batch, `output.log` is overwritten with one line per team (or
endpoint pair in mirrored mode) and one line with the games without a winner:

```text
Team0 (Player1 and Player3) wins 70 games
Team1 (Player2 and Player4) wins 29 games
No contest: 1 games
```

In mirrored mode the first two lines read `Pair A (endpoints 0 and 2) wins N games`
and `Pair B (endpoints 1 and 3) wins N games`. Forfeited games count for the
winning team; `no_contest` games are counted only in the last line.

### Game log (`Domino:GameLogPath`, default `games.log`)

Every requested turn and every final result is written as a readable line (the
same messages as the console log). The file is truncated when a batch starts and
appended for every game of the batch. It is never the statistics file.

### Game records (`Domino:GameRecordPath`, optional)

When configured, the master application writes one JSON object per game (JSON
Lines) to that file. The file is truncated when a batch starts. Schema
`domino_game_record_v1`:

```json
{
  "schema": "domino_game_record_v1",
  "game_id": "uuid",
  "batch_seed": 123,
  "game_index": 0,
  "mirrored": false,
  "endpoints": ["url p0", "url p1", "url p2", "url p3"],
  "hands": [[7 ints], [7 ints], [7 ints], [7 ints]],
  "turns": [
    {"turn": 1, "player": "p0", "tile": 27, "position": "head", "accepted": true, "reason": null,
     "head_before": null, "tail_before": null, "head_after": 6, "tail_after": 6}
  ],
  "outcome": {
    "reason": "domino | blocked | forfeit | no_contest",
    "winning_team": 0,
    "winners": ["p0", "p2"],
    "blocker": "p1",
    "blocker_pips": 10,
    "next_player_pips": 12,
    "disqualified": ["p3"],
    "final_hands": [[ints], [ints], [ints], [ints]]
  }
}
```

- `batch_seed` is null for an unseeded batch; `game_index` is the deal index within
  the batch (both games of a mirrored pair share it).
- `mirrored` is true only for the second, team-swapped game of a mirrored pair.
- `endpoints` and `hands` are in seat order; `hands` are the hands after `[6|6]`
  has been moved to `p0`.
- `turns` contains every requested turn, including rejected moves. `tile` is null
  when the player gave no valid response (timeout, transport error, or a response
  that could not be parsed). The `*_before`/`*_after` values are the table ends
  before and after the turn (unchanged for passes and rejected moves).
- `blocker`, `blocker_pips` and `next_player_pips` are set only for `blocked`
  games. `winning_team` is null and `winners` is empty for `no_contest`.

