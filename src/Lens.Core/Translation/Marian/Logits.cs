namespace Lens.Core.Translation.Marian;

public static class Logits
{
    /// <summary>
    /// Index of the highest logit, never returning <paramref name="bannedId"/>
    /// (Marian configs ban the pad token via bad_words_ids).
    /// </summary>
    public static int ArgMax(ReadOnlySpan<float> logits, int bannedId)
    {
        if (logits.IsEmpty)
        {
            throw new ArgumentException("Logits must not be empty.", nameof(logits));
        }

        var best = -1;
        var bestValue = float.NegativeInfinity;
        for (var i = 0; i < logits.Length; i++)
        {
            if (i != bannedId && (best < 0 || logits[i] > bestValue))
            {
                best = i;
                bestValue = logits[i];
            }
        }

        return best;
    }
}
