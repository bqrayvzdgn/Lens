using System.Text.Json;

namespace Lens.App.Settings;

internal static class SettingsStore
{
    /// <summary>
    /// Loads settings, writing the defaults on first run so the user has a file to edit.
    /// Throws <see cref="InvalidOperationException"/> with all problems when the file is unusable.
    /// </summary>
    public static async Task<LensSettings> LoadOrCreateAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            var defaults = new LensSettings();
            await JsonFiles.WriteAtomicAsync(path, defaults, cancellationToken).ConfigureAwait(false);
            return defaults;
        }

        LensSettings? settings;
        try
        {
            settings = await JsonFiles.ReadAsync<LensSettings>(path, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"{path} is not valid JSON: {ex.Message}", ex);
        }

        if (settings is null)
        {
            throw new InvalidOperationException($"{path} is empty.");
        }

        var problems = settings.Validate();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"{path} has invalid values:{Environment.NewLine}- "
                + string.Join(Environment.NewLine + "- ", problems));
        }

        return settings;
    }
}
