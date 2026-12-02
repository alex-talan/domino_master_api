namespace Application.Domino;

public enum GameEndReason
{
    Domino,
    Blocked,
    Forfeit,
    NoContest
}

public static class GameEndReasonExtensions
{
    /// <summary>The protocol name used in /end notifications and game records.</summary>
    public static string ToWireName(this GameEndReason reason) => reason switch
    {
        GameEndReason.Domino => "domino",
        GameEndReason.Blocked => "blocked",
        GameEndReason.Forfeit => "forfeit",
        GameEndReason.NoContest => "no_contest",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null)
    };
}

/// <summary>The authoritative result of one game, in seat order (index 0 is p0).</summary>
public sealed record GameOutcome(
    Guid GameId,
    GameEndReason Reason,
    int? WinningTeam,
    IReadOnlyList<int> Winners,
    int? Blocker,
    int? BlockerPips,
    int? NextPlayerPips,
    IReadOnlyList<int> Disqualified,
    IReadOnlyList<IReadOnlyList<int>> InitialHands,
    IReadOnlyList<IReadOnlyList<int>> FinalHands);
