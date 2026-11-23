using Lens.Core.Imaging;

namespace Lens.Core.Detection;

/// <summary>A learned subtitle band, as fractions (0..1) of the game window's client height.</summary>
public sealed record SubtitleBand(double Top, double Bottom)
{
    public bool IsValid => Top >= 0 && Bottom <= 1 && Bottom > Top;
}

/// <summary>
/// Finds where a game draws its subtitles, so the user never has to select a region.
/// It starts with a wide search area in the lower part of the game window (where almost every game
/// puts subtitles), records where dialog lines are found, and narrows the capture to that band — less OCR
/// work and less world text picked up. If the band sees no dialog for a long time, it forgets it and
/// searches wide again.
/// </summary>
public sealed class SubtitleRegionLearner
{
    /// <summary>
    /// Search area, as fractions of the client area. Nearly the full width: GTA Vice City's long subtitle lines
    /// span almost the whole screen and lost their first words with a 10% margin ("ke my head out of the gutter").
    /// Corner HUD such as minimaps and speedometers is kept out by the centre and dialog filters instead.
    /// </summary>
    public const double SearchTop = 0.60;
    public const double SearchBottom = 0.97;
    public const double SearchLeft = 0.02;
    public const double SearchRight = 0.98;

    /// <summary>Dialog lines needed before narrowing to a band.</summary>
    public const int HitsToLearn = 2;

    /// <summary>The band extends this many line heights past the observed lines (lines vary, text wraps).</summary>
    private const double MarginInLineHeights = 1.5;

    private readonly TimeProvider _time;
    private readonly TimeSpan _forgetAfter;
    private readonly List<(double Top, double Bottom, double Margin)> _hits = [];
    private DateTimeOffset _lastHit;

    public SubtitleRegionLearner(TimeProvider time, TimeSpan forgetAfter, SubtitleBand? learned)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(forgetAfter, TimeSpan.Zero);
        _time = time;
        _forgetAfter = forgetAfter;
        Band = learned is { IsValid: true } ? learned : null;
        _lastHit = time.GetUtcNow();
    }

    /// <summary>The current band, or null while still searching wide.</summary>
    public SubtitleBand? Band { get; private set; }

    /// <summary>The screen region to capture for a game window with the given client bounds.</summary>
    public PixelRect RegionFor(PixelRect client)
    {
        if (Band is not null && _time.GetUtcNow() - _lastHit >= _forgetAfter)
        {
            // Nothing seen in the band for a long time: it may be wrong (or the game moved its subtitles).
            Band = null;
            _hits.Clear();
            _lastHit = _time.GetUtcNow();
        }

        var top = Band?.Top ?? SearchTop;
        var bottom = Band?.Bottom ?? SearchBottom;

        var x = client.X + (int)(client.Width * SearchLeft);
        var y = client.Y + (int)(client.Height * top);
        var width = (int)(client.Width * (SearchRight - SearchLeft));
        var height = Math.Max(PixelRect.MinHeight, (int)Math.Ceiling(client.Height * (bottom - top)));
        return new PixelRect(x, y, Math.Max(PixelRect.MinWidth, width), height);
    }

    /// <summary>Records a dialog line found at <paramref name="screenBounds"/>. Returns true when the band changed.</summary>
    public bool Observe(PixelRect client, PixelRect screenBounds, int lineHeight)
    {
        if (client.Height <= 0)
        {
            return false;
        }

        _lastHit = _time.GetUtcNow();

        var top = (double)(screenBounds.Y - client.Y) / client.Height;
        var bottom = (double)(screenBounds.Y + screenBounds.Height - client.Y) / client.Height;
        var margin = MarginInLineHeights * Math.Max(lineHeight, 1) / client.Height;
        _hits.Add((top, bottom, margin));

        if (_hits.Count < HitsToLearn)
        {
            return false;
        }

        var learned = new SubtitleBand(
            Math.Max(SearchTop, _hits.Min(hit => hit.Top - hit.Margin)),
            Math.Min(SearchBottom, _hits.Max(hit => hit.Bottom + hit.Margin)));

        // A band that does not cover the line it was built from would be wrong; keep searching wide.
        if (!learned.IsValid || learned == Band)
        {
            return false;
        }

        Band = learned;
        return true;
    }
}
