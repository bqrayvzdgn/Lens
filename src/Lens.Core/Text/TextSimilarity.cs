namespace Lens.Core.Text;

/// <summary>
/// Similarity based on Levenshtein distance. Used to treat OCR re-reads of the same line
/// that differ by a character or two ("northern" vs "northem") as the same text.
/// </summary>
public static class TextSimilarity
{
    public static bool AreSimilar(string a, string b, double threshold)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(threshold, 0.0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(threshold, 1.0);
        return Ratio(a, b) >= threshold;
    }

    /// <summary>Returns 1.0 for identical strings and 0.0 for completely different ones.</summary>
    public static double Ratio(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        var longest = Math.Max(a.Length, b.Length);
        if (longest == 0)
        {
            return 1.0;
        }

        return 1.0 - (double)Distance(a, b) / longest;
    }

    private static int Distance(string a, string b)
    {
        // Two-row dynamic programming; dialog lines are short so O(n*m) is fine.
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];

        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(
                    Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
