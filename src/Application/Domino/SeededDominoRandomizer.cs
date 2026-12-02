namespace Application.Domino;

/// <summary>
/// Platform-independent deterministic shuffle (SplitMix64 + Fisher-Yates), so a batch
/// seed reproduces the same deals on every machine and runtime version.
/// </summary>
public sealed class SeededDominoRandomizer(ulong seed) : IDominoRandomizer
{
    private const ulong Golden = 0x9E3779B97F4A7C15;

    public static SeededDominoRandomizer ForGame(long batchSeed, int gameIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(batchSeed);
        ArgumentOutOfRangeException.ThrowIfNegative(gameIndex);
        return new SeededDominoRandomizer(Mix((ulong)batchSeed + (((ulong)gameIndex + 1) * Golden)));
    }

    public IReadOnlyList<int> Shuffle(IReadOnlyList<int> values)
    {
        int[] result = values.ToArray();
        ulong state = seed;
        for (int index = result.Length - 1; index > 0; index--)
        {
            state += Golden;
            int swapIndex = (int)(Mix(state) % (ulong)(index + 1));
            (result[index], result[swapIndex]) = (result[swapIndex], result[index]);
        }

        return result;
    }

    private static ulong Mix(ulong value)
    {
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EB;
        return value ^ (value >> 31);
    }
}

/// <summary>Returns the same, already shuffled deal for every game (mirrored pairs).</summary>
public sealed class FixedDealRandomizer(IReadOnlyList<int> deal) : IDominoRandomizer
{
    public IReadOnlyList<int> Shuffle(IReadOnlyList<int> values) => deal;
}
