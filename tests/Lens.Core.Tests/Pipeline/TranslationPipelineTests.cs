using Lens.Core.Detection;
using Lens.Core.Imaging;
using Lens.Core.Pipeline;
using Lens.Core.Tests.Imaging;
using Lens.Core.Text;
using Lens.Core.Translation;
using Microsoft.Extensions.Time.Testing;

namespace Lens.Core.Tests.Pipeline;

public sealed class TranslationPipelineTests : IDisposable
{
    private const string LineA = "We can only cross the northern pass before dawn.";
    private const string LineB = "The king is dead. Long live the queen.";

    private readonly FakeGate _gate = new();
    private readonly FakeSource _source = new();
    private readonly FakeRecognizer _ocr = new();
    private readonly FakeTranslator _translator = new();
    private readonly RecordingOverlay _overlay = new();
    private readonly FakeTimeProvider _time = new();
    private readonly string _cacheDirectory = Path.Combine(Path.GetTempPath(), "lens-tests", Guid.NewGuid().ToString("N"));
    private readonly TranslationCache _cache;
    private readonly TranslationPipeline _sut;
    private byte _gray = 20;

    public TranslationPipelineTests()
    {
        _cache = TranslationCache.LoadAsync(Path.Combine(_cacheDirectory, "c.json"), CancellationToken.None).GetAwaiter().GetResult();
        _sut = new TranslationPipeline(
            _gate, _source, _ocr, new TwoEqualReadingsStabilizer(), new FrameChangeDetector(cellThreshold: 12),
            _cache, _translator, _overlay, new PipelineOptions(), _time);
    }

    public void Dispose()
    {
        if (Directory.Exists(_cacheDirectory))
        {
            Directory.Delete(_cacheDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task TickAsync_NoRegion_ReturnsNoFrame()
    {
        _source.Frame = null;

        Assert.Equal(TickOutcome.NoFrame, (await _sut.TickAsync(CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task TickAsync_NewLine_PendsThenTranslatesAndShows()
    {
        _ocr.Text = LineA;

        Assert.Equal(TickOutcome.Pending, (await TickWithNewPixels()).Outcome);
        Assert.Equal(TickOutcome.Translated, (await Tick()).Outcome);

        Assert.Equal("tr:" + LineA, _overlay.Shown);
        Assert.Equal(1, _translator.Calls);
    }

    [Fact]
    public async Task TickAsync_NewLine_PassesOriginalTextPlacementToOverlay()
    {
        _ocr.Bounds = new PixelRect(40, 60, 120, 22);

        await ShowLine(LineA);

        Assert.Equal(new TextPlacement(new PixelRect(40, 60, 120, 22), 22), _overlay.Placement);
    }

    [Fact]
    public async Task TickAsync_RegionAwayFromScreenOrigin_ReportsPlacementInScreenPixels()
    {
        _source.Origin = (192, 900);
        _ocr.Bounds = new PixelRect(40, 60, 120, 22);

        _ocr.Text = LineA;
        await TickWithNewPixels();
        var result = await Tick();

        var expected = new TextPlacement(new PixelRect(232, 960, 120, 22), 22);
        Assert.Equal(expected, _overlay.Placement);
        Assert.Equal(expected, result.Placement);
    }

    [Fact]
    public async Task TickAsync_OnlyHudTextInRegion_HidesWithoutTranslating()
    {
        _ocr.Text = "GAMZE";

        var result = await TickWithNewPixels();

        Assert.Equal(TickOutcome.Hidden, result.Outcome);
        Assert.Equal(0, _translator.Calls);
    }

    [Fact]
    public async Task TickAsync_PixelsUnchangedAfterShowing_SkipsOcr()
    {
        await ShowLine(LineA);
        var ocrCallsBefore = _ocr.Calls;

        var result = await Tick();

        Assert.Equal(TickOutcome.Unchanged, result.Outcome);
        Assert.Equal(ocrCallsBefore, _ocr.Calls);
    }

    [Fact]
    public async Task TickAsync_PixelNoiseButSameLine_IgnoresWithoutFading()
    {
        await ShowLine(LineA);

        var result = await TickWithNewPixels();

        Assert.Equal(TickOutcome.NoiseIgnored, result.Outcome);
        Assert.Equal(0, _overlay.FadeCalls);
    }

    [Fact]
    public async Task TickAsync_OcrSlipOnShownLine_CountsAsSameLine()
    {
        await ShowLine(LineA);
        _ocr.Text = "We can only cross the northem pass before dawn.";

        Assert.Equal(TickOutcome.NoiseIgnored, (await TickWithNewPixels()).Outcome);
        Assert.Equal(1, _translator.Calls);
    }

    [Fact]
    public async Task TickAsync_NewLineWhileShowing_FadesUntilNewLineIsShown()
    {
        await ShowLine(LineA);
        _ocr.Text = LineB;

        await TickWithNewPixels();

        Assert.Equal(1, _overlay.FadeCalls);
        Assert.Equal("tr:" + LineA, _overlay.Shown);

        await Tick();

        Assert.Equal("tr:" + LineB, _overlay.Shown);
    }

    [Fact]
    public async Task TickAsync_LineSeenBefore_UsesCacheWithoutTranslating()
    {
        await ShowLine(LineA);
        await ShowLine(LineB);

        _ocr.Text = LineA;
        await TickWithNewPixels();
        var result = await Tick();

        Assert.Equal(TickOutcome.CacheHit, result.Outcome);
        Assert.Equal(2, _translator.Calls);
        Assert.Equal("tr:" + LineA, _overlay.Shown);
    }

    [Fact]
    public async Task TickAsync_DialogClosedAfterMinimumDisplay_HidesAfterSecondBlankReading()
    {
        await ShowLine(LineA);
        _time.Advance(TimeSpan.FromSeconds(10));
        _ocr.Text = "";

        Assert.Equal(TickOutcome.Pending, (await TickWithNewPixels()).Outcome);
        Assert.True(_overlay.IsVisible);

        Assert.Equal(TickOutcome.Hidden, (await Tick()).Outcome);
        Assert.False(_overlay.IsVisible);
    }

    [Fact]
    public async Task TickAsync_ShortLineEndsQuickly_TurkishStaysForMinimumDisplay()
    {
        // NFS Heat: "And the bad?" was on screen for ~0.7 s; the Turkish vanished with it.
        await ShowLine("And the bad?");
        _time.Advance(TimeSpan.FromMilliseconds(300));
        _ocr.Text = "";

        await TickWithNewPixels();
        Assert.Equal(TickOutcome.Lingering, (await Tick()).Outcome);
        Assert.True(_overlay.IsVisible);
        Assert.Equal("tr:And the bad?", _overlay.Shown);

        // Minimum for "tr:And the bad?" (15 chars): 1200 + 15 * 50 = 1950 ms after it was shown.
        _time.Advance(TimeSpan.FromMilliseconds(1700));
        Assert.Equal(TickOutcome.Hidden, (await Tick()).Outcome);
        Assert.False(_overlay.IsVisible);
    }

    [Fact]
    public async Task TickAsync_NewLineDuringMinimumDisplay_ReplacesItImmediately()
    {
        await ShowLine("And the bad?");
        _ocr.Text = "";
        await TickWithNewPixels();
        await Tick();

        await ShowLine(LineB);

        Assert.Equal("tr:" + LineB, _overlay.Shown);
        Assert.True(_overlay.IsVisible);
    }

    [Fact]
    public async Task TickAsync_NoDialogWhileDriving_StaysHiddenWithoutFlipping()
    {
        // Regression: with nothing on screen, blank readings alternated Pending/Hidden every tick.
        _ocr.Text = "";

        Assert.Equal(TickOutcome.Hidden, (await TickWithNewPixels()).Outcome);
        Assert.Equal(TickOutcome.Hidden, (await TickWithNewPixels()).Outcome);
        Assert.Equal(TickOutcome.Unchanged, (await Tick()).Outcome);
    }

    [Fact]
    public async Task TickAsync_GarageMenuText_IsNeverTranslated()
    {
        // NFS Heat garage: "Unlocked at REP Level" was translated or shown 18 times in one session.
        _ocr.Text = "Unlocked at REP Level";

        await TickWithNewPixels();
        await TickWithNewPixels();
        await TickWithNewPixels();

        Assert.Equal(0, _translator.Calls);
        Assert.False(_overlay.IsVisible);
    }

    [Fact]
    public async Task TickAsync_ExclamationReadAsL_WaitsForCleanReading()
    {
        _ocr.Text = "Keep goingl";
        await TickWithNewPixels();
        await TickWithNewPixels();
        Assert.Equal(0, _translator.Calls);

        _ocr.Text = "Keep going.";
        await TickWithNewPixels();
        await Tick();

        Assert.Equal("tr:Keep going.", _overlay.Shown);
    }

    [Fact]
    public async Task TickAsync_SingleBlankReadingWhileLineSettles_DoesNotLoseTheLine()
    {
        // NFS Heat: "And the bad?" / blank / "And the bad?" while the subtitle faded in.
        _ocr.Text = "And the bad?";
        Assert.Equal(TickOutcome.Pending, (await TickWithNewPixels()).Outcome);

        _ocr.Text = "";
        Assert.Equal(TickOutcome.Pending, (await TickWithNewPixels()).Outcome);

        _ocr.Text = "And the bad?";
        Assert.Equal(TickOutcome.Translated, (await TickWithNewPixels()).Outcome);
    }

    [Fact]
    public async Task TickAsync_TranslationFails_HidesOverlayAndCachesNothing()
    {
        _translator.FailWith = TranslationError.RateLimited;
        _ocr.Text = LineA;

        await TickWithNewPixels();
        var result = await Tick();

        Assert.Equal(TickOutcome.TranslationFailed, result.Outcome);
        Assert.Equal(TranslationError.RateLimited, result.Error);
        Assert.False(_overlay.IsVisible);
        Assert.Equal(0, _cache.Count);
    }

    [Fact]
    public async Task TickAsync_GameLosesFocus_HidesOnceAndRestoresOnReturn()
    {
        await ShowLine(LineA);
        _gate.Active = false;

        Assert.Equal(TickOutcome.Inactive, (await Tick()).Outcome);
        await Tick();
        Assert.Equal(1, _overlay.HideCalls);
        Assert.False(_overlay.IsVisible);

        _gate.Active = true;
        await Tick();

        Assert.True(_overlay.IsVisible);
        Assert.Equal("tr:" + LineA, _overlay.Shown);
    }

    private async Task ShowLine(string line)
    {
        _ocr.Text = line;
        await TickWithNewPixels();
        await Tick();
    }

    private Task<TickResult> TickWithNewPixels()
    {
        _gray = (byte)(_gray == 20 ? 200 : 20);
        _source.Frame = TestFrames.Solid(200, 40, _gray);
        return Tick();
    }

    private Task<TickResult> Tick()
    {
        _source.Frame ??= TestFrames.Solid(200, 40, _gray);
        return _sut.TickAsync(CancellationToken.None);
    }

    private sealed class FakeGate : IForegroundGate
    {
        public bool Active { get; set; } = true;

        public bool IsTargetActive() => Active;
    }

    private sealed class FakeSource : IFrameSource
    {
        public Frame? Frame { get; set; }

        public (int X, int Y) Origin { get; set; }

        public ValueTask<Frame?> CaptureAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(Frame is null
                ? null
                : new Frame(Frame.Width, Frame.Height, Frame.Stride, Frame.Bgra, Origin.X, Origin.Y));
    }

    private sealed class FakeRecognizer : ITextRecognizer
    {
        public string Text { get; set; } = "";

        public int Calls { get; private set; }

        public PixelRect Bounds { get; set; } = new(10, 50, 180, 24);

        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(Frame frame, CancellationToken cancellationToken)
        {
            Calls++;
            IReadOnlyList<OcrLine> lines = Text.Length == 0 ? [] : [new OcrLine(Text, Bounds)];
            return Task.FromResult(lines);
        }
    }

    private sealed class FakeTranslator : ITranslator
    {
        public TranslationError? FailWith { get; set; }

        public int Calls { get; private set; }

        public Task<TranslationResult> TranslateAsync(string text, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(FailWith is { } error
                ? TranslationResult.Failure(error)
                : TranslationResult.Success("tr:" + text));
        }
    }

    private sealed class RecordingOverlay : IOverlaySink
    {
        public string? Shown { get; private set; }

        public TextPlacement? Placement { get; private set; }

        public bool IsVisible { get; private set; }

        public int FadeCalls { get; private set; }

        public int HideCalls { get; private set; }

        public void Show(string text, TextPlacement? placement)
        {
            Shown = text;
            Placement = placement;
            IsVisible = true;
        }

        public void Fade() => FadeCalls++;

        public void Hide()
        {
            HideCalls++;
            IsVisible = false;
        }
    }

    /// <summary>Minimal test double; the real rule lives in TextStabilizer.</summary>
    private sealed class TwoEqualReadingsStabilizer : ITextStabilizer
    {
        private string? _last;

        public StabilizerDecision Observe(string normalizedText)
        {
            if (normalizedText.Length < TextStabilizer.MinTextLength)
            {
                return StabilizerDecision.Empty;
            }

            var decision = normalizedText == _last ? StabilizerDecision.Stable : StabilizerDecision.Pending;
            _last = normalizedText;
            return decision;
        }

        public void Reset() => _last = null;
    }
}
