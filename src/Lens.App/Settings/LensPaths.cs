namespace Lens.App.Settings;

/// <summary>Where Lens keeps its files: %APPDATA%\Lens.</summary>
internal static class LensPaths
{
    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lens");

    public static string SettingsFile { get; } = Path.Combine(Root, "settings.json");

    public static string ProfilesDirectory { get; } = Path.Combine(Root, "profiles");

    public static string CacheDirectory { get; } = Path.Combine(Root, "cache");

    public static string LogsDirectory { get; } = Path.Combine(Root, "logs");

    public static string DefaultModelDirectory { get; } = Path.Combine(Root, "models", "opus-mt-tc-big-en-tr");

    /// <summary>A file name derived from a process name, safe on any file system.</summary>
    public static string SafeFileName(string processName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);
        var invalid = Path.GetInvalidFileNameChars();
        var chars = processName.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars).ToLowerInvariant();
    }
}
