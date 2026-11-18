using System.Text.Json;
using Lens.App.Logging;
using Lens.App.Settings;
using Lens.Core.Detection;

namespace Lens.App.Profiles;

/// <summary>
/// A game Lens is enabled for, and the subtitle band it learned there (null until learned).
/// Older profile files with a hand-drawn "Region" still load; that field is simply ignored now.
/// </summary>
public sealed record GameProfile(string ProcessName, SubtitleBand? Band);

/// <summary>One JSON file per game in %APPDATA%\Lens\profiles. Thread-safe.</summary>
internal sealed class GameProfileStore
{
    private readonly string _directory;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, GameProfile> _profiles;

    private GameProfileStore(string directory, Dictionary<string, GameProfile> profiles)
    {
        _directory = directory;
        _profiles = profiles;
    }

    public static async Task<GameProfileStore> LoadAsync(string directory, FileLog log, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var profiles = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                var profile = await JsonFiles.ReadAsync<GameProfile>(file, cancellationToken).ConfigureAwait(false);
                if (profile is not null && !string.IsNullOrWhiteSpace(profile.ProcessName))
                {
                    profiles[profile.ProcessName] = profile.Band is { IsValid: false } ? profile with { Band = null } : profile;
                }
                else
                {
                    log.Warn("profile.skipped", ("file", file), ("reason", "incomplete"));
                }
            }
            catch (JsonException ex)
            {
                log.Warn("profile.skipped", ("file", file), ("reason", ex.Message));
            }
        }

        return new GameProfileStore(directory, profiles);
    }

    public bool TryGet(string processName, out GameProfile profile)
    {
        lock (_gate)
        {
            return _profiles.TryGetValue(processName, out profile!);
        }
    }

    public async Task SaveAsync(GameProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        await JsonFiles.WriteAtomicAsync(PathFor(profile.ProcessName), profile, cancellationToken).ConfigureAwait(false);

        lock (_gate)
        {
            _profiles[profile.ProcessName] = profile;
        }
    }

    public void Remove(string processName)
    {
        lock (_gate)
        {
            _profiles.Remove(processName);
        }

        File.Delete(PathFor(processName));
    }

    private string PathFor(string processName) =>
        Path.Combine(_directory, LensPaths.SafeFileName(processName) + ".json");
}
