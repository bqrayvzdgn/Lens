using Lens.Core.Imaging;
using Lens.Core.Text;

namespace Lens.Core.Pipeline;

/// <summary>Captures the configured screen region. Returns null when no region is set.</summary>
public interface IFrameSource
{
    ValueTask<Frame?> CaptureAsync(CancellationToken cancellationToken);
}

public interface ITextRecognizer
{
    /// <summary>Returns the recognized lines with their bounds in frame pixels; empty when there is no text.</summary>
    Task<IReadOnlyList<OcrLine>> RecognizeAsync(Frame frame, CancellationToken cancellationToken);
}

/// <summary>Where the original dialog text sits on screen (physical pixels), so the subtitle can replace it.</summary>
public sealed record TextPlacement(PixelRect Bounds, int LineHeight);

/// <summary>The subtitle window. Implementations marshal to the UI thread and must be idempotent.</summary>
public interface IOverlaySink
{
    /// <param name="placement">Screen position of the original text; null when unknown.</param>
    void Show(string text, TextPlacement? placement);

    /// <summary>Fade the current subtitle: new English text is appearing underneath it.</summary>
    void Fade();

    void Hide();
}

/// <summary>Whether the game this pipeline serves is the foreground window right now.</summary>
public interface IForegroundGate
{
    bool IsTargetActive();
}
