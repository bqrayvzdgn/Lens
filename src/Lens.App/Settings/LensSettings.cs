using Lens.Core.Input;

namespace Lens.App.Settings;

public sealed record HotkeySettings
{
    /// <summary>Turns Lens on/off for the game in the foreground.</summary>
    public string ToggleGame { get; init; } = "Ctrl+Shift+F9";

    public string ToggleOverlay { get; init; } = "Ctrl+Shift+F10";

    public string Pause { get; init; } = "Ctrl+Shift+F11";
}

/// <summary>User settings from %APPDATA%\Lens\settings.json. Validated once at startup.</summary>
public sealed record LensSettings
{
    /// <summary>How often the region is checked while dialog is on screen or was recently.</summary>
    public int CaptureIntervalMs { get; init; } = 100;

    /// <summary>Faster checks while a new line is settling, so it is confirmed sooner.</summary>
    public int SettlingIntervalMs { get; init; } = 50;

    /// <summary>Slower checks after a few seconds without dialog, to leave the CPU to the game.</summary>
    public int IdleIntervalMs { get; init; } = 250;

    /// <summary>How long a line may stay "not yet final" before the stabilizer's fallback applies.</summary>
    public int MaxPendingMs { get; init; } = 1500;

    /// <summary>Luminance change (0-255) of one grid cell that counts as "pixels changed".</summary>
    public int ChangeCellThreshold { get; init; } = 12;

    public double SameTextSimilarity { get; init; } = 0.8;

    /// <summary>Lines further than this (fraction of the capture width) from the centre are not subtitles. 0.5 = off.</summary>
    public double SubtitleCenterTolerance { get; init; } = 0.15;

    /// <summary>Translate only text that ends like a sentence (or starts with "NAME:"). Off for games without punctuation.</summary>
    public bool RequireSentenceEnd { get; init; } = true;

    public string OcrLanguage { get; init; } = "en-US";

    public bool OcrUpscale { get; init; } = true;

    /// <summary>Folder with the ONNX translation model; null means %APPDATA%\Lens\models\opus-mt-tc-big-en-tr.</summary>
    public string? ModelDirectory { get; init; }

    /// <summary>
    /// CPU threads for translation. Measured on a Ryzen 5 5500 with a game running (2026-11-18): with spinning
    /// off, 2 threads are as fast as 6 (~138 ms/line) and use half the CPU time.
    /// </summary>
    public int TranslatorThreads { get; init; } = 2;

    /// <summary>
    /// Lets translation threads busy-wait between steps. Off by default: in the same measurement spinning made
    /// translation slower (212 vs 138 ms/line) and burned ~10x the CPU time.
    /// </summary>
    public bool TranslatorSpinning { get; init; }

    public string FontFamily { get; init; } = "Segoe UI";

    /// <summary>Opacity of the subtitle while new English text is settling underneath it.</summary>
    public double FadedOpacity { get; init; } = 0.35;

    public HotkeySettings Hotkeys { get; init; } = new();

    /// <summary>Returns human-readable problems; empty when the settings are usable.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();

        if (CaptureIntervalMs is < 50 or > 5000)
        {
            problems.Add($"{nameof(CaptureIntervalMs)} must be between 50 and 5000.");
        }

        if (SettlingIntervalMs < 20 || SettlingIntervalMs > CaptureIntervalMs)
        {
            problems.Add($"{nameof(SettlingIntervalMs)} must be between 20 and {nameof(CaptureIntervalMs)}.");
        }

        if (IdleIntervalMs < CaptureIntervalMs || IdleIntervalMs > 5000)
        {
            problems.Add($"{nameof(IdleIntervalMs)} must be between {nameof(CaptureIntervalMs)} and 5000.");
        }

        if (MaxPendingMs is < 100 or > 10000)
        {
            problems.Add($"{nameof(MaxPendingMs)} must be between 100 and 10000.");
        }

        if (ChangeCellThreshold is < 1 or > 255)
        {
            problems.Add($"{nameof(ChangeCellThreshold)} must be between 1 and 255.");
        }

        if (SameTextSimilarity is < 0 or > 1)
        {
            problems.Add($"{nameof(SameTextSimilarity)} must be between 0 and 1.");
        }

        if (SubtitleCenterTolerance is < 0 or > 0.5)
        {
            problems.Add($"{nameof(SubtitleCenterTolerance)} must be between 0 and 0.5.");
        }

        if (TranslatorThreads < 1 || TranslatorThreads > Environment.ProcessorCount)
        {
            problems.Add($"{nameof(TranslatorThreads)} must be between 1 and {Environment.ProcessorCount}.");
        }

        if (FadedOpacity is < 0 or > 1)
        {
            problems.Add($"{nameof(FadedOpacity)} must be between 0 and 1.");
        }

        foreach (var (name, value) in new[]
                 {
                     (nameof(OcrLanguage), OcrLanguage),
                     (nameof(FontFamily), FontFamily),
                 })
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                problems.Add($"{name} must not be empty.");
            }
        }

        foreach (var (name, value) in new[]
                 {
                     ("Hotkeys.ToggleGame", Hotkeys.ToggleGame),
                     ("Hotkeys.ToggleOverlay", Hotkeys.ToggleOverlay),
                     ("Hotkeys.Pause", Hotkeys.Pause),
                 })
        {
            if (!HotkeyGesture.TryParse(value, out var gesture))
            {
                problems.Add($"{name} '{value}' is not a valid shortcut (example: Ctrl+Shift+F9).");
            }
            else if (gesture.UsesAltGr)
            {
                problems.Add($"{name} '{value}' uses Ctrl+Alt, which is AltGr on Turkish keyboards.");
            }
        }

        return problems;
    }
}
