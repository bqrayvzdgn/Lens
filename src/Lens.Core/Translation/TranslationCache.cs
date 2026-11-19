using System.Text.Encodings.Web;
using System.Text.Json;

namespace Lens.Core.Translation;

/// <summary>
/// Persistent per-game translation cache (cache key -> translation), stored as readable JSON.
/// Writes are atomic: a temp file is written and then moved over the original.
/// </summary>
public sealed class TranslationCache
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Keep ş/ğ/ı readable in the file instead of ş escapes.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _filePath;
    private readonly Dictionary<string, string> _entries;
    private readonly Lock _gate = new();
    private bool _isDirty;

    private TranslationCache(string filePath, Dictionary<string, string> entries, bool recoveredFromCorruption)
    {
        _filePath = filePath;
        _entries = entries;
        RecoveredFromCorruption = recoveredFromCorruption;
    }

    /// <summary>True when the file on disk was unreadable and was moved aside as "*.corrupt".</summary>
    public bool RecoveredFromCorruption { get; }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public bool IsDirty
    {
        get
        {
            lock (_gate)
            {
                return _isDirty;
            }
        }
    }

    /// <param name="migrateKey">
    /// Applied to every key read from disk, so a cache written with an older key format keeps working.
    /// When any key changes, the cache is marked dirty and the file is rewritten on the next save.
    /// </param>
    public static async Task<TranslationCache> LoadAsync(
        string filePath, CancellationToken cancellationToken, Func<string, string>? migrateKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (!File.Exists(filePath))
        {
            return new TranslationCache(filePath, NewDictionary(), recoveredFromCorruption: false);
        }

        Dictionary<string, string>? loaded;
        try
        {
            var stream = File.OpenRead(filePath);
            await using (stream.ConfigureAwait(false))
            {
                loaded = await JsonSerializer
                    .DeserializeAsync<Dictionary<string, string>>(stream, JsonOptions, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (JsonException)
        {
            File.Move(filePath, filePath + ".corrupt", overwrite: true);
            return new TranslationCache(filePath, NewDictionary(), recoveredFromCorruption: true);
        }

        var entries = NewDictionary();
        var migrated = false;
        foreach (var (key, value) in loaded ?? [])
        {
            var current = migrateKey?.Invoke(key) ?? key;
            if (current.Length == 0)
            {
                migrated = true;
                continue;
            }

            migrated |= !string.Equals(current, key, StringComparison.Ordinal);
            entries[current] = value;
        }

        return new TranslationCache(filePath, entries, recoveredFromCorruption: false) { _isDirty = migrated };
    }

    public bool TryGet(string cacheKey, out string translation)
    {
        ArgumentNullException.ThrowIfNull(cacheKey);
        lock (_gate)
        {
            return _entries.TryGetValue(cacheKey, out translation!);
        }
    }

    public void Set(string cacheKey, string translation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(translation);
        lock (_gate)
        {
            _entries[cacheKey] = translation;
            _isDirty = true;
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, string> snapshot;
        lock (_gate)
        {
            if (!_isDirty)
            {
                return;
            }

            snapshot = new Dictionary<string, string>(_entries, StringComparer.Ordinal);
            _isDirty = false;
        }

        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(_filePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = _filePath + ".tmp";
            var stream = File.Create(tempPath);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, snapshot, JsonOptions, cancellationToken)
                    .ConfigureAwait(false);
            }

            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch
        {
            // Keep the data marked unsaved so the next save retries; the caller handles the error.
            lock (_gate)
            {
                _isDirty = true;
            }

            throw;
        }
    }

    private static Dictionary<string, string> NewDictionary() => new(StringComparer.Ordinal);
}
