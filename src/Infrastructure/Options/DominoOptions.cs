namespace Infrastructure.Options;

public sealed class DominoOptions
{
    public const string SectionName = "Domino";

    public static IReadOnlyList<string> DefaultAllowedPlayerHosts { get; } = ["localhost", "127.0.0.1"];

    public string[] PlayerEndpoints { get; init; } = [];

    public int PlayerTimeoutSeconds { get; init; } = 10;

    /// <summary>Upper bound for one synchronous POST /start batch.</summary>
    public int BatchTimeoutSeconds { get; init; } = 3600;

    /// <summary>Readable per-turn and per-game log, truncated at batch start.</summary>
    public string GameLogPath { get; init; } = "games.log";

    /// <summary>Optional JSON Lines game records; empty disables them.</summary>
    public string? GameRecordPath { get; init; }

    /// <summary>Hosts accepted in a POST /start endpoint override; empty means <see cref="DefaultAllowedPlayerHosts"/>.</summary>
    public string[] AllowedPlayerHosts { get; init; } = [];
}
