using System.Text;

namespace Lens.Core.Text;

/// <summary>
/// Turns raw OCR output into a canonical form so that the same on-screen line
/// always maps to the same string and cache key.
/// </summary>
public static class TextNormalizer
{
    public static string Normalize(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);

        var composed = raw.Normalize(NormalizationForm.FormC);
        var builder = new StringBuilder(composed.Length);
        var pendingSpace = false;

        foreach (var ch in composed)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        return TrimEdgeNoise(builder.ToString());
    }

    /// <summary>
    /// Removes stray marks OCR picks up from the scene at the ends of a line, e.g. "' Now get rid ... us!'",
    /// "We did it! -", "We did it! •". Leading: anything before the first letter or digit.
    /// Trailing: anything after the last letter, digit or sentence-ending mark (. ! ? …).
    /// </summary>
    private static string TrimEdgeNoise(string text)
    {
        var start = 0;
        while (start < text.Length && !char.IsLetterOrDigit(text[start]))
        {
            start++;
        }

        var end = text.Length;
        while (end > start && !char.IsLetterOrDigit(text[end - 1]) && !IsSentenceEnd(text[end - 1]))
        {
            end--;
        }

        return text[start..end].Trim();
    }

    private static bool IsSentenceEnd(char ch) => ch is '.' or '!' or '?' or '…';

    /// <summary>
    /// Cache keys are case-insensitive and must never depend on the current culture:
    /// under tr-TR, ToLower() maps 'I' to dotless 'ı' and would split the cache.
    /// </summary>
    /// <remarks>
    /// Keys also ignore whitespace and typographic variants, because OCR reads the same line as
    /// "Aw, I dunno..." one time and "Aw, Idunno..." the next, or returns a curly quote for a straight one.
    /// The key is idempotent: applying it to a key returns the same key.
    /// </remarks>
    public static string ToCacheKey(string normalized)
    {
        ArgumentNullException.ThrowIfNull(normalized);

        var builder = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            switch (ch)
            {
                case '\u2018' or '\u2019' or '`' or '\u00B4':
                    builder.Append('\'');
                    break;
                case '\u201C' or '\u201D':
                    builder.Append('"');
                    break;
                case '\u2013' or '\u2014':
                    builder.Append('-');
                    break;
                case '\u2026':
                    builder.Append("...");
                    break;
                default:
                    builder.Append(char.ToLowerInvariant(ch));
                    break;
            }
        }

        return builder.ToString();
    }
}
