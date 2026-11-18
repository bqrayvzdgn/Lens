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
    /// <summary>How often the region is checked. Lower reacts faster; OCR still runs only when pixels change.</summary>
    public int CaptureIntervalMs { get; init; } = 100;

    /// <summary>How long a line may stay "not yet final" before the stabilizer's fallback applies.</summary>
    public int MaxPendingMs { get; init; } = 1500;

    /// <summary>Luminance change (0-255) of one grid cell that counts as "pixels changed".</summary>
    public int ChangeCellThreshold { get; init; } = 12;

    public double SameTextSimilarity { get; init; } = 0.8;

    /// <summary>Lines further than this (fraction of the capture width) from the centre are not subtitles. 0.5 = off.</summary>
    public double SubtitleCenterTolerance { get; init; } = 0.15;

    public string OcrLanguage { get; init; } = "en-US";

    public bool OcrUpscale { get; init; } = true;

    /// <summary>Folder with the ONNX translation model; null means %APPDATA%\Lens\models\opus-mt-tc-big-en-tr.</summary>
    public string? ModelDirectory { get; init; }

    /// <summary>CPU threads for translation. Keep it below the core count so the game keeps its share.</summary>
    public int TranslatorThreads { get; init; } = 6;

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
