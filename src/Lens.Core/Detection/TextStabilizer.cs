using Lens.Core.Text;

namespace Lens.Core.Detection;

public enum StabilizerDecision
{
    /// <summary>Not settled yet; keep reading.</summary>
    Pending,

    /// <summary>The text is final; translate it.</summary>
    Stable,

    /// <summary>No meaningful text (dialog box closed or empty).</summary>
    Empty,
}

public interface ITextStabilizer
{
    StabilizerDecision Observe(string normalizedText);

    void Reset();
}

/// <summary>
/// Decides when a dialog line is "final" and worth translating.
/// It is fed one normalized OCR reading per tick, and only while the pipeline is waiting for new text.
/// Typical inputs it has to cope with:
///   typewriter effect:  "We ca" -> "We can only" -> "We can only cross." -> "We can only cross."
///   OCR flicker on an animated background: "northern" / "northem" alternating, never identical twice
///   dialog closed:      "" or a stray "|" from a frame border
/// </summary>
public sealed class TextStabilizer : ITextStabilizer
{
    /// <summary>Readings with fewer letters than this are noise (borders, sparks, HUD digits), not dialog.</summary>
    public const int MinTextLength = 3;

    /// <summary>Two readings at least this similar are the same line read with OCR flicker.</summary>
    private const double FlickerSimilarity = 0.8;

    private readonly TimeProvider _time;
    private readonly TimeSpan _maxPending;

    /// <summary>How many recent readings a new reading is compared against.</summary>
    private const int RecentReadings = 4;

    private readonly Queue<string> _recent = new(RecentReadings);
    private string? _candidate;

    /// <summary>When the current run of mutually similar readings started.</summary>
    private DateTimeOffset _candidateSince;

    public TextStabilizer(TimeProvider time, TimeSpan maxPending)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxPending, TimeSpan.Zero);
        _time = time;
        _maxPending = maxPending;
    }

    /// <summary>Feed one normalized OCR reading; returns whether the text is final.</summary>
    public StabilizerDecision Observe(string normalizedText)
    {
        ArgumentNullException.ThrowIfNull(normalizedText);

        if (normalizedText.Count(char.IsLetter) < MinTextLength)
        {
            return StabilizerDecision.Empty;
        }

        // Exact equality, not similarity: a typewriter line that is one character short of
        // finished would otherwise count as "settled". Compared with the last few readings, not just the
        // previous one: while a subtitle fades in over a moving scene, OCR alternates between a clean
        // reading and a slightly noisy one ("A", "'A'", "A"), and the clean one should win right away.
        if (_recent.Contains(normalizedText, StringComparer.Ordinal))
        {
            return StabilizerDecision.Stable;
        }

        var now = _time.GetUtcNow();
        var previous = _candidate;
        var isFlicker = previous is not null && TextSimilarity.AreSimilar(previous, normalizedText, FlickerSimilarity);
        if (!isFlicker)
        {
            // New content (or random scene noise): start the wait over.
            _candidateSince = now;
        }

        _candidate = normalizedText;
        if (_recent.Count == RecentReadings)
        {
            _recent.Dequeue();
        }

        _recent.Enqueue(normalizedText);

        // Fallback for OCR flicker over moving video, where a real line never reads identically twice:
        // accept it once similar readings have persisted long enough. Random noise from the scene is
        // never similar to the previous reading, so it keeps restarting the wait and is never translated.
        return isFlicker && now - _candidateSince >= _maxPending
            ? StabilizerDecision.Stable
            : StabilizerDecision.Pending;
    }

    /// <summary>Forget the current candidate (called after a decision is acted on).</summary>
    public void Reset()
    {
        _candidate = null;
        _candidateSince = default;
        _recent.Clear();
    }
}
