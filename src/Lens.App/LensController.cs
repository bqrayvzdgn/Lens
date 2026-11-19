using Lens.App.Capture;
using Lens.App.Input;
using Lens.App.Logging;
using Lens.App.Overlay;
using Lens.App.Profiles;
using Lens.App.Settings;
using Lens.Core.Detection;
using Lens.Core.Pipeline;
using Lens.Core.Text;
using Lens.Core.Translation;

namespace Lens.App;

/// <summary>
/// Runs the capture loop and owns the per-game session: when a game with a saved profile comes to the
/// foreground, its region and cache are loaded and a fresh pipeline is built for it.
/// All pipeline work happens under one lock, so hotkey actions never race a tick.
/// </summary>
internal sealed class LensController : IDisposable
{
    private static readonly TimeSpan CacheSaveInterval = TimeSpan.FromSeconds(30);

    /// <summary>Forget a learned subtitle band after this long without dialog in it, and search wide again.</summary>
    private static readonly TimeSpan ForgetBandAfter = TimeSpan.FromMinutes(2);

    private readonly LensSettings _settings;
    private readonly FileLog _log;
    private readonly ForegroundProcess _foreground;
    private readonly GameProfileStore _profiles;
    private readonly GdiRegionCapture _capture;
    private readonly ITextRecognizer _recognizer;
    private readonly ITranslator _translator;
    private readonly OverlaySink _overlay;
    private readonly TimeProvider _time;
    private readonly PollingPolicy _polling;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();

    private Task? _loop;
    private GameSession? _session;
    private volatile bool _paused;
    private DateTimeOffset _lastCacheSave;
    private TranslationError? _lastReportedError;
    private int _consecutiveTickFailures;
    private (TickOutcome Outcome, string? Text) _lastLogged;
    private DateTimeOffset _lastDialogAt;

    public LensController(
        LensSettings settings,
        FileLog log,
        ForegroundProcess foreground,
        GameProfileStore profiles,
        GdiRegionCapture capture,
        ITextRecognizer recognizer,
        ITranslator translator,
        OverlaySink overlay,
        TimeProvider time)
    {
        _settings = settings;
        _log = log;
        _foreground = foreground;
        _profiles = profiles;
        _capture = capture;
        _recognizer = recognizer;
        _translator = translator;
        _overlay = overlay;
        _time = time;
        _lastCacheSave = time.GetUtcNow();
        _polling = new PollingPolicy
        {
            Settling = TimeSpan.FromMilliseconds(settings.SettlingIntervalMs),
            Active = TimeSpan.FromMilliseconds(settings.CaptureIntervalMs),
            Idle = TimeSpan.FromMilliseconds(settings.IdleIntervalMs),
        };
        _polling.Validate();
    }

    /// <summary>Raised from the loop thread with a Turkish (title, message) for the tray.</summary>
    public event Action<string, string>? Warning;

    public bool IsPaused => _paused;

    public void Start()
    {
        if (_loop is not null)
        {
            throw new InvalidOperationException("The controller is already running.");
        }

        _loop = RunAsync(_stop.Token);
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        _overlay.SetPaused(paused);
        _log.Info("controller.paused", ("paused", paused));
    }

    /// <summary>
    /// Turns Lens on or off for a game. On: a profile is saved and subtitles are searched for automatically.
    /// Off: the profile is removed and the overlay hidden. Returns true when Lens is now on for the game.
    /// </summary>
    public async Task<bool> ToggleGameAsync(string processName, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_profiles.TryGet(processName, out _))
            {
                await SaveCacheAsync(cancellationToken).ConfigureAwait(false);
                _profiles.Remove(processName);
                if (string.Equals(_session?.Game, processName, StringComparison.OrdinalIgnoreCase))
                {
                    _session = null;
                    _capture.SetRegion(null);
                    _overlay.Hide();
                }

                _log.Info("game.disabled", ("game", processName));
                return false;
            }

            var profile = new GameProfile(processName, Band: null);
            await _profiles.SaveAsync(profile, cancellationToken).ConfigureAwait(false);
            await SwitchToAsync(profile, cancellationToken).ConfigureAwait(false);
            _log.Info("game.enabled", ("game", processName));
            return true;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task StopAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            await _loop.ConfigureAwait(false);
        }

        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            await SaveCacheAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Call after <see cref="StopAsync"/> has completed.</summary>
    public void Dispose()
    {
        _stop.Dispose();
        _lock.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_polling.Active, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var outcome = await TickOnceAsync(cancellationToken).ConfigureAwait(false);
                    _consecutiveTickFailures = 0;

                    // Fast while a line settles, slow when nothing is being said (see PollingPolicy).
                    var now = _time.GetUtcNow();
                    if (outcome is { } seen && PollingPolicy.IsDialogActivity(seen))
                    {
                        _lastDialogAt = now;
                    }

                    var next = _polling.NextInterval(outcome, now - _lastDialogAt);
                    if (timer.Period != next)
                    {
                        timer.Period = next;
                    }
                }
#pragma warning disable CA1031 // One failed tick (OCR/capture glitch) must not stop the subtitles for good.
                catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
                {
                    // Log the first failure and then every 50th, so a persistent fault doesn't flood the log.
                    if (_consecutiveTickFailures++ % 50 == 0)
                    {
                        _log.Error("tick.failed", ex, ("consecutive", _consecutiveTickFailures));
                    }
                }
                finally
                {
                    _lock.Release();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    /// <summary>Runs one tick; returns its outcome, or null when paused or no game session is active.</summary>
    private async Task<TickOutcome?> TickOnceAsync(CancellationToken cancellationToken)
    {
        if (_paused)
        {
            return null;
        }

        var foreground = _foreground.GetName();
        if (foreground is not null
            && !string.Equals(_session?.Game, foreground, StringComparison.OrdinalIgnoreCase)
            && _profiles.TryGet(foreground, out var profile))
        {
            await SwitchToAsync(profile, cancellationToken).ConfigureAwait(false);
        }

        if (_session is null)
        {
            return null;
        }

        // Follow the game window: the capture region is derived from its client area every tick, so moving
        // or resizing the window (or changing resolution) needs no setup.
        var client = string.Equals(foreground, _session.Game, StringComparison.OrdinalIgnoreCase)
            ? ForegroundProcess.GetClientBounds()
            : null;
        if (client is { } bounds)
        {
            _capture.SetRegion(_session.Learner.RegionFor(bounds));
        }

        var result = await _session.Pipeline.TickAsync(cancellationToken).ConfigureAwait(false);
        Report(result);

        // Learn only from lines that were actually shown; re-reads of the same line (often noisy while the
        // subtitle fades) would otherwise keep stretching the band and re-saving the profile.
        if (client is { } window
            && result.Outcome is TickOutcome.Translated or TickOutcome.CacheHit
            && result.Placement is { } placement
            && _session.Learner.Observe(window, placement.Bounds, placement.LineHeight))
        {
            await SaveBandAsync(_session, cancellationToken).ConfigureAwait(false);
        }

        if (_time.GetUtcNow() - _lastCacheSave >= CacheSaveInterval)
        {
            await SaveCacheAsync(cancellationToken).ConfigureAwait(false);
        }

        return result.Outcome;
    }

    private async Task SwitchToAsync(GameProfile profile, CancellationToken cancellationToken)
    {
        await SaveCacheAsync(cancellationToken).ConfigureAwait(false);

        var cachePath = Path.Combine(LensPaths.CacheDirectory, LensPaths.SafeFileName(profile.ProcessName) + ".json");
        var cache = await TranslationCache
            .LoadAsync(cachePath, cancellationToken, migrateKey: TextNormalizer.ToCacheKey)
            .ConfigureAwait(false);
        if (cache.RecoveredFromCorruption)
        {
            _log.Warn("cache.corrupt_recovered", ("game", profile.ProcessName), ("path", cachePath));
        }

        _overlay.Hide();
        _capture.SetRegion(null);

        var pipeline = new TranslationPipeline(
            new ProcessGate(_foreground, profile.ProcessName),
            _capture,
            _recognizer,
            new TextStabilizer(_time, TimeSpan.FromMilliseconds(_settings.MaxPendingMs)),
            new FrameChangeDetector(_settings.ChangeCellThreshold),
            cache,
            _translator,
            _overlay,
            new PipelineOptions
            {
                SameTextSimilarity = _settings.SameTextSimilarity,
                SubtitleCenterTolerance = _settings.SubtitleCenterTolerance,
                RequireSentenceEnd = _settings.RequireSentenceEnd,
            },
            _time);

        var learner = new SubtitleRegionLearner(_time, ForgetBandAfter, profile.Band);
        _session = new GameSession(profile.ProcessName, pipeline, cache, learner);
        _log.Info("session.started",
            ("game", profile.ProcessName),
            ("band", profile.Band is { } band ? $"{band.Top:F3}-{band.Bottom:F3}" : "searching"),
            ("cachedLines", cache.Count));
    }

    private async Task SaveBandAsync(GameSession session, CancellationToken cancellationToken)
    {
        var band = session.Learner.Band;
        _log.Info("subtitle.band_learned", ("game", session.Game),
            ("band", band is null ? "searching" : $"{band.Top:F3}-{band.Bottom:F3}"));

        try
        {
            await _profiles.SaveAsync(new GameProfile(session.Game, band), cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            _log.Error("profile.save_failed", ex, ("game", session.Game));
        }
    }

    private void Report(TickResult result)
    {
        switch (result.Outcome)
        {
            case TickOutcome.Unchanged or TickOutcome.Inactive or TickOutcome.NoFrame:
                return;

            case TickOutcome.TranslationFailed:
                _log.Warn("tick", ("outcome", result.Outcome), ("chars", result.SourceLength), ("error", result.Error),
                    ("text", Snippet(result.SourceText)));
                if (result.Error is TranslationError.RateLimited or TranslationError.CircuitOpen
                    && _lastReportedError is not (TranslationError.RateLimited or TranslationError.CircuitOpen))
                {
                    Warning?.Invoke(
                        "Çeviri şu an yapılamıyor",
                        "Çeviri motoru art arda hata verdi; Lens biraz sonra tekrar deneyecek. Ayrıntı log dosyasında.");
                }

                _lastReportedError = result.Error;
                return;

            case TickOutcome.Translated or TickOutcome.CacheHit:
                _lastReportedError = null;
                break;
        }

        // The same outcome for the same text repeats every tick (e.g. Hidden while no dialog is up); log it once.
        var signature = (result.Outcome, result.SourceText);
        if (signature == _lastLogged)
        {
            return;
        }

        _lastLogged = signature;
        _log.Info("tick", ("outcome", result.Outcome), ("chars", result.SourceLength),
            ("ocrMs", (int)result.Ocr.TotalMilliseconds),
            ("translateMs", (int)result.Translation.TotalMilliseconds),
            ("latencyMs", (int)result.Latency.TotalMilliseconds),
            ("text", Snippet(result.SourceText)));
    }

    /// <summary>Game text only (never user data); shortened to keep the log readable.</summary>
    private static string Snippet(string? text)
    {
        const int MaxLength = 80;
        if (string.IsNullOrEmpty(text))
        {
            return "-";
        }

        return text.Length <= MaxLength ? text : string.Concat(text.AsSpan(0, MaxLength), "…");
    }

    private async Task SaveCacheAsync(CancellationToken cancellationToken)
    {
        _lastCacheSave = _time.GetUtcNow();
        if (_session is null)
        {
            return;
        }

        try
        {
            await _session.Cache.SaveAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            _log.Error("cache.save_failed", ex, ("game", _session.Game));
        }
        catch (UnauthorizedAccessException ex)
        {
            _log.Error("cache.save_failed", ex, ("game", _session.Game));
        }
    }

    private sealed record GameSession(
        string Game, TranslationPipeline Pipeline, TranslationCache Cache, SubtitleRegionLearner Learner);
}
