using System.Text.RegularExpressions;
using Lens.Core.Imaging;

namespace Lens.Core.Text;

/// <summary>One line of OCR output and where it sits inside the captured region (region pixels).</summary>
public readonly record struct OcrLine(string Text, PixelRect Bounds);

/// <summary>The dialog text kept from one OCR pass, with its position and the original line height.</summary>
public sealed record RecognizedText(string Text, PixelRect? Bounds, int LineHeight)
{
    public static RecognizedText Empty { get; } = new(string.Empty, null, 0);
}

/// <summary>
/// Keeps OCR lines that look like spoken dialog and drops world/HUD text that happens to be in the region.
/// Built from a real NFS Heat session: subtitles read like "ANA: Any news?" (sentence case, often with an
/// upper-case speaker name), while the noise was "GAMZE" (licence plate), "HIGH" (HUD) and
/// "SELECT ESC BACK ACCESSIBILITY o PARTY" (menu) — single words or mostly upper case.
/// </summary>
public static partial class DialogFilter
{
    /// <summary>
    /// A line counts as dialog when it has a speaker prefix ("ROSHNI: ...") followed by lower-case text,
    /// or when it has at least two words and lower-case letters are the majority.
    /// </summary>
    public static bool IsDialogLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var speaker = SpeakerPrefix().Match(line);
        if (speaker.Success)
        {
            return line[speaker.Length..].Any(char.IsLower);
        }

        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(word => word.Any(char.IsLetter));
        if (words < 2)
        {
            return false;
        }

        var lower = line.Count(char.IsLower);
        var upper = line.Count(char.IsUpper);
        return lower > upper;
    }

    /// <summary>
    /// Final check on the combined, normalized dialog text before it may be translated.
    /// Checked against every line Lens showed in NFS Heat (2026-11-18/19 logs):
    /// <list type="bullet">
    /// <item>Any non-ASCII letter rejects the reading. All 21 such readings were OCR garbage from text fading
    /// in over the scene ("Welcome back! I know QlßCilåééåilftRéåSy to find."); none was real English dialog.</item>
    /// <item>With <paramref name="requireSentenceEnd"/>, the text must end like a sentence (. ! ? …, optionally
    /// followed by a closing quote) or start with a speaker name ("LUCAS: ..."). This drops garage-menu text
    /// ("Unlocked at REP Level"), store banners and half-read lines ("Yep, they"). It also drops readings where
    /// OCR turned a final "!" into "l" ("Keep goingl"); the clean reading that follows is accepted instead.
    /// Turn it off for games whose subtitles have no punctuation.</item>
    /// </list>
    /// </summary>
    public static bool IsPlausibleDialog(string normalizedText, bool requireSentenceEnd)
    {
        ArgumentNullException.ThrowIfNull(normalizedText);

        if (normalizedText.Any(ch => char.IsLetter(ch) && ch > '\u007F'))
        {
            return false;
        }

        if (!requireSentenceEnd || SpeakerPrefix().IsMatch(normalizedText))
        {
            return true;
        }

        var end = normalizedText.TrimEnd('"', '\'', '”', '’', ')');
        return end.Length > 0 && end[^1] is '.' or '!' or '?' or '…';
    }

    /// <summary>Joins the dialog lines, in reading order, with their combined bounds and median height.</summary>
    public static RecognizedText Combine(IReadOnlyList<OcrLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var kept = lines.Where(line => IsDialogLine(line.Text)).ToList();
        return Merge(kept);
    }

    /// <summary>
    /// Like <see cref="Combine(IReadOnlyList{OcrLine})"/>, but also drops lines whose horizontal centre is far from
    /// the centre of the captured area. Subtitles are centred; menu tooltips and side panels are not
    /// (NFS Heat's pause-menu tip "Subscribe to Origin Access..." sat at ~72% of the screen width).
    /// </summary>
    /// <param name="areaWidth">Width of the captured area, which is centred on the game window.</param>
    /// <param name="centerTolerance">Allowed distance from the centre as a fraction of <paramref name="areaWidth"/>;
    /// 0.5 or more disables the check.</param>
    public static RecognizedText Combine(IReadOnlyList<OcrLine> lines, int areaWidth, double centerTolerance)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfLessThan(areaWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(centerTolerance, 0.0);

        var center = areaWidth / 2.0;
        var maxOffset = centerTolerance * areaWidth;
        var kept = lines
            .Where(line => IsDialogLine(line.Text))
            .Where(line => Math.Abs(line.Bounds.X + (line.Bounds.Width / 2.0) - center) <= maxOffset)
            .ToList();
        return Merge(kept);
    }

    private static RecognizedText Merge(List<OcrLine> kept)
    {
        if (kept.Count == 0)
        {
            return RecognizedText.Empty;
        }

        var left = kept.Min(line => line.Bounds.X);
        var top = kept.Min(line => line.Bounds.Y);
        var right = kept.Max(line => line.Bounds.X + line.Bounds.Width);
        var bottom = kept.Max(line => line.Bounds.Y + line.Bounds.Height);

        var heights = kept.Select(line => line.Bounds.Height).Order().ToList();
        var medianHeight = heights[heights.Count / 2];

        return new RecognizedText(
            string.Join(' ', kept.Select(line => line.Text)),
            new PixelRect(left, top, right - left, bottom - top),
            medianHeight);
    }

    /// <summary>"ANA:", "ROSHNI:", "LT. MERCER:" at the start of a line.</summary>
    [GeneratedRegex(@"^\s*[A-Z][A-Z0-9 .'\-]{1,24}:\s*")]
    private static partial Regex SpeakerPrefix();
}
