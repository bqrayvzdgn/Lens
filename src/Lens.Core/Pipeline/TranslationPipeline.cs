using System.Diagnostics;
using Lens.Core.Detection;
using Lens.Core.Text;
using Lens.Core.Translation;

namespace Lens.Core.Pipeline;

public enum TickOutcome
{
    /// <summary>The game is not in the foreground; the overlay is hidden.</summary>
    Inactive,

    /// <summary>No region configured.</summary>
    NoFrame,

    /// <summary>Pixels did not change; nothing else ran.</summary>
    Unchanged,

    /// <summary>Pixels changed but OCR read the line already shown (animation, OCR slip).</summary>
    NoiseIgnored,

    /// <summary>New text is still settling.</summary>
    Pending,

    /// <summary>The dialog box is empty or closed; the overlay is hidden.</summary>
    Hidden,

    /// <summary>The English line is gone, but the Turkish stays up until its minimum display time ends.</summary>
    Lingering,

    /// <summary>The text settled back to the line already shown; it is shown again at full opacity.</summary>
    Restored,

    CacheHit,

    Translated,

    TranslationFailed,
}

public sealed record TickResult(TickOutcome Outcome, string? SourceText = null, TranslationError? Error = null)
{
    public int SourceLength => SourceText?.Length ?? 0;

    /// <summary>Time spent in OCR during this tick.</summary>
    public TimeSpan Ocr { get; init; }

    /// <summary>Time spent translating during this tick (zero on a cache hit).</summary>
    public TimeSpan Translation { get; init; }

    /// <summary>For a shown line: time from the first OCR of the new text until it was shown.</summary>
    public TimeSpan Latency { get; init; }

    /// <summary>Screen position of the dialog text read this tick, when it was accepted as dialog.</summary>
    public TextPlacement? Placement { get; init; }
}

public sealed record PipelineOptions
{
    /// <summary>OCR readings at least this similar to the shown line count as the same line.</summary>
    public double SameTextSimilarity { get; init; } = 0.8;

    /// <summary>
    /// How far (fraction of the capture width) a line's centre may be from the capture centre and still count
    /// as a subtitle. Keeps off-centre menu tooltips out; 0.5 turns the check off for left-aligned subtitles.
    /// </summary>
    public double SubtitleCenterTolerance { get; init; } = 0.15;

    /// <summary>
    /// Only text that ends like a sentence (or starts with "NAME:") is translated; see
    /// <see cref="DialogFilter.IsPlausibleDialog"/>. Turn off for games whose subtitles have no punctuation.
    /// </summary>
    public bool RequireSentenceEnd { get; init; } = true;

    /// <summary>
    /// Short lines can be on screen for well under a second (NFS Heat: "And the bad?" for ~0.7 s), so the
    /// Turkish stays at least this long, plus <see cref="MinDisplayPerCharacter"/> per character of it,
    /// even after the English is gone. A new line replaces it immediately.
    /// </summary>
    public TimeSpan MinDisplayBase { get; init; } = TimeSpan.FromMilliseconds(1200);

    public TimeSpan MinDisplayPerCharacter { get; init; } = TimeSpan.FromMilliseconds(50);

    public TimeSpan MinDisplayMax { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Consecutive readings without dialog before the line counts as ended. One blank frame while a subtitle
    /// fades in must not throw away the line that is settling.
    /// </summary>
    public int EmptyReadingsToEnd { get; init; } = 2;

    public TimeSpan MinDisplayFor(string translation) =>
        TimeSpan.FromTicks(Math.Min(
            MinDisplayMax.Ticks,
            MinDisplayBase.Ticks + (MinDisplayPerCharacter.Ticks * translation.Length)));

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(SameTextSimilarity, 0.0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(SameTextSimilarity, 1.0);
        ArgumentOutOfRangeException.ThrowIfLessThan(SubtitleCenterTolerance, 0.0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(SubtitleCenterTolerance, 0.5);
        ArgumentOutOfRangeException.ThrowIfLessThan(MinDisplayBase, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(MinDisplayPerCharacter, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(MinDisplayMax, MinDisplayBase);
        ArgumentOutOfRangeException.ThrowIfLessThan(EmptyReadingsToEnd, 1);
    }
}

/// <summary>
/// One capture-to-subtitle step per tick, for a single game. Not thread-safe: call
/// <see cref="TickAsync"/> from one loop at a time.
/// </summary>
public sealed class TranslationPipeline
{
    private readonly IForegroundGate _gate;
    private readonly IFrameSource _source;
    private readonly ITextRecognizer _recognizer;
    private readonly ITextStabilizer _stabilizer;
    private readonly FrameChangeDetector _detector;
    private readonly TranslationCache _cache;
    private readonly ITranslator _translator;
    private readonly IOverlaySink _overlay;
    private readonly PipelineOptions _options;
    private readonly TimeProvider _time;

    private bool _wasActive = true;
    private int _emptyStreak;
    private DateTimeOffset _shownAt;
    private DateTimeOffset? _hideAt;
    private bool _faded;
    private bool _awaitingStable;
    private long _awaitingSince;
    private string? _shownSource;
    private string? _shownTranslation;
    private TextPlacement? _shownPlacement;

    public TranslationPipeline(
        IForegroundGate gate,
        IFrameSource source,
        ITextRecognizer recognizer,
        ITextStabilizer stabilizer,
        FrameChangeDetector detector,
        TranslationCache cache,
        ITranslator translator,
        IOverlaySink overlay,
        PipelineOptions options,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(recognizer);
        ArgumentNullException.ThrowIfNull(stabilizer);
        ArgumentNullException.ThrowIfNull(detector);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(translator);
        ArgumentNullException.ThrowIfNull(overlay);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        options.Validate();

        _gate = gate;
        _source = source;
        _recognizer = recognizer;
        _stabilizer = stabilizer;
        _detector = detector;
        _cache = cache;
        _translator = translator;
        _overlay = overlay;
        _options = options;
        _time = time;
    }

    public async Task<TickResult> TickAsync(CancellationToken cancellationToken)
    {
        if (!_gate.IsTargetActive())
        {
            if (_wasActive)
            {
                _overlay.Hide();
                _wasActive = false;
            }

            return new TickResult(TickOutcome.Inactive);
        }

        if (!_wasActive)
        {
            _wasActive = true;
            if (_shownTranslation is not null)
            {
                _overlay.Show(_shownTranslation, _shownPlacement);
            }
        }

        // A line whose English is gone stays until its minimum display time is over.
        if (_hideAt is { } hideAt && _time.GetUtcNow() >= hideAt)
        {
            ClearShown();
            return new TickResult(TickOutcome.Hidden);
        }

        var frame = await _source.CaptureAsync(cancellationToken).ConfigureAwait(false);
        if (frame is null)
        {
            return new TickResult(TickOutcome.NoFrame);
        }

        var pixelsChanged = _detector.HasChanged(frame);
        // Keep reading while a line settles or while deciding whether a blank reading means "line ended".
        if (!pixelsChanged && !_awaitingStable && _emptyStreak == 0)
        {
            return new TickResult(TickOutcome.Unchanged);
        }

        var ocrStarted = Stopwatch.GetTimestamp();
        var lines = await _recognizer.RecognizeAsync(frame, cancellationToken).ConfigureAwait(false);
        var ocr = Stopwatch.GetElapsedTime(ocrStarted);

        // Only lines that look like dialog; plates, HUD and menu text in the region are dropped here.
        var recognized = DialogFilter.Combine(lines, frame.Width, _options.SubtitleCenterTolerance);
        var text = TextNormalizer.Normalize(recognized.Text);
        var placement = recognized.Bounds is { } bounds
            ? new TextPlacement(bounds with { X = bounds.X + frame.OriginX, Y = bounds.Y + frame.OriginY }, recognized.LineHeight)
            : null;

        // Menu text, half-read lines and OCR garbage count as "no dialog", so the clean reading is waited for.
        if (!DialogFilter.IsPlausibleDialog(text, _options.RequireSentenceEnd))
        {
            text = string.Empty;
            placement = null;
        }

        if (text.Count(char.IsLetter) < TextStabilizer.MinTextLength)
        {
            // Nothing settling and nothing on screen (e.g. driving with no dialog): nothing to decide.
            if (!_awaitingStable && _shownTranslation is null)
            {
                _emptyStreak = 0;
                return new TickResult(TickOutcome.Hidden) { Ocr = ocr };
            }

            // Already ended and only waiting out the minimum display time.
            if (!_awaitingStable && _hideAt is not null)
            {
                _emptyStreak = 0;
                return new TickResult(TickOutcome.Lingering) { Ocr = ocr };
            }

            // A line is settling or shown. Wait for a second blank reading before calling it ended.
            if (++_emptyStreak < _options.EmptyReadingsToEnd)
            {
                return new TickResult(TickOutcome.Pending, text) { Ocr = ocr };
            }

            _emptyStreak = 0;
            _awaitingStable = false;
            _stabilizer.Reset();
            return EndLine(ocr);
        }

        _emptyStreak = 0;

        if (!_awaitingStable)
        {
            if (IsShownLine(text))
            {
                return new TickResult(TickOutcome.NoiseIgnored, text) { Ocr = ocr, Placement = placement };
            }

            // New English is appearing under the old subtitle: fade it until the new line settles.
            _awaitingStable = true;
            _awaitingSince = ocrStarted;
            if (_shownTranslation is not null)
            {
                _overlay.Fade();
                _faded = true;
            }
        }

        var decision = _stabilizer.Observe(text);
        if (decision == StabilizerDecision.Pending)
        {
            return new TickResult(TickOutcome.Pending, text) { Ocr = ocr };
        }

        _awaitingStable = false;
        _stabilizer.Reset();

        if (decision == StabilizerDecision.Empty)
        {
            return EndLine(ocr);
        }

        if (IsShownLine(text))
        {
            _shownPlacement = placement;
            _hideAt = null;
            _faded = false;
            _overlay.Show(_shownTranslation!, placement);
            return new TickResult(TickOutcome.Restored, text) { Ocr = ocr, Placement = placement };
        }

        var cacheKey = TextNormalizer.ToCacheKey(text);
        if (_cache.TryGet(cacheKey, out var cached))
        {
            ShowNew(text, cached, placement);
            return new TickResult(TickOutcome.CacheHit, text) { Ocr = ocr, Latency = Stopwatch.GetElapsedTime(_awaitingSince), Placement = placement };
        }

        var translateStarted = Stopwatch.GetTimestamp();
        var result = await _translator.TranslateAsync(text, cancellationToken).ConfigureAwait(false);
        var translation = Stopwatch.GetElapsedTime(translateStarted);
        if (!result.IsSuccess)
        {
            // Leave the original English visible rather than a stale or empty subtitle.
            ClearShown();
            return new TickResult(TickOutcome.TranslationFailed, text, result.Error) { Ocr = ocr, Translation = translation };
        }

        _cache.Set(cacheKey, result.Text);
        ShowNew(text, result.Text, placement);
        return new TickResult(TickOutcome.Translated, text)
        {
            Ocr = ocr,
            Translation = translation,
            Latency = Stopwatch.GetElapsedTime(_awaitingSince),
            Placement = placement,
        };
    }

    /// <summary>The English line ended: hide now, or keep the Turkish up until its minimum display time.</summary>
    private TickResult EndLine(TimeSpan ocr)
    {
        if (_shownTranslation is null)
        {
            _overlay.Hide();
            return new TickResult(TickOutcome.Hidden) { Ocr = ocr };
        }

        var hideAt = _shownAt + _options.MinDisplayFor(_shownTranslation);
        if (_time.GetUtcNow() >= hideAt)
        {
            ClearShown();
            return new TickResult(TickOutcome.Hidden) { Ocr = ocr };
        }

        _hideAt = hideAt;
        if (_faded)
        {
            // It was faded because new text seemed to appear; it turned out to be the line ending. Undo it.
            _overlay.Show(_shownTranslation, _shownPlacement);
            _faded = false;
        }

        return new TickResult(TickOutcome.Lingering) { Ocr = ocr };
    }

    private bool IsShownLine(string text) =>
        _shownSource is not null && TextSimilarity.AreSimilar(text, _shownSource, _options.SameTextSimilarity);

    private void ShowNew(string source, string translation, TextPlacement? placement)
    {
        _shownSource = source;
        _shownTranslation = translation;
        _shownPlacement = placement;
        _shownAt = _time.GetUtcNow();
        _hideAt = null;
        _faded = false;
        _overlay.Show(translation, placement);
    }

    private void ClearShown()
    {
        _shownSource = null;
        _shownTranslation = null;
        _shownPlacement = null;
        _hideAt = null;
        _faded = false;
        _overlay.Hide();
    }
}
