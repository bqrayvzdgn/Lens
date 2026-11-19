using Lens.Core.Translation;

namespace Lens.Core.Tests.Translation;

public sealed class TranslationCacheTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lens-tests", Guid.NewGuid().ToString("N"));

    private string CachePath => Path.Combine(_directory, "game.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_MissingFile_ReturnsEmptyCache()
    {
        var cache = await TranslationCache.LoadAsync(CachePath, CancellationToken.None);

        Assert.Equal(0, cache.Count);
        Assert.False(cache.RecoveredFromCorruption);
    }

    [Fact]
    public async Task SaveAsync_ThenLoad_RoundTripsTurkishText()
    {
        var cache = await TranslationCache.LoadAsync(CachePath, CancellationToken.None);
        cache.Set("hello, traveler.", "Merhaba, yolcu. Şafak sökmeden ığdır'a gideriz.");

        await cache.SaveAsync(CancellationToken.None);
        var reloaded = await TranslationCache.LoadAsync(CachePath, CancellationToken.None);

        Assert.True(reloaded.TryGet("hello, traveler.", out var translation));
        Assert.Equal("Merhaba, yolcu. Şafak sökmeden ığdır'a gideriz.", translation);
    }

    [Fact]
    public async Task SaveAsync_TurkishText_IsWrittenReadableNotEscaped()
    {
        var cache = await TranslationCache.LoadAsync(CachePath, CancellationToken.None);
        cache.Set("dawn", "şafak");

        await cache.SaveAsync(CancellationToken.None);

        Assert.Contains("şafak", await File.ReadAllTextAsync(CachePath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAsync_AfterSave_ClearsDirtyAndLeavesNoTempFile()
    {
        var cache = await TranslationCache.LoadAsync(CachePath, CancellationToken.None);
        cache.Set("a", "b");

        await cache.SaveAsync(CancellationToken.None);

        Assert.False(cache.IsDirty);
        Assert.False(File.Exists(CachePath + ".tmp"));
    }

    [Fact]
    public async Task LoadAsync_CorruptFile_MovesItAsideAndStartsEmpty()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(CachePath, "{ this is not json");

        var cache = await TranslationCache.LoadAsync(CachePath, CancellationToken.None);

        Assert.True(cache.RecoveredFromCorruption);
        Assert.Equal(0, cache.Count);
        Assert.True(File.Exists(CachePath + ".corrupt"));
    }

    [Fact]
    public async Task LoadAsync_WithKeyMigration_RekeysOldEntriesAndMarksDirty()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(CachePath, """{ "aw, i dunno...": "Bilmem ki...", "": "ignored" }""");

        var cache = await TranslationCache.LoadAsync(
            CachePath, CancellationToken.None, migrateKey: key => key.Replace(" ", "", StringComparison.Ordinal));

        Assert.True(cache.TryGet("aw,idunno...", out var translation));
        Assert.Equal("Bilmem ki...", translation);
        Assert.Equal(1, cache.Count);
        Assert.True(cache.IsDirty);
    }

    [Fact]
    public async Task LoadAsync_MigrationChangesNothing_StaysClean()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(CachePath, """{ "dawn": "şafak" }""");

        var cache = await TranslationCache.LoadAsync(CachePath, CancellationToken.None, migrateKey: key => key);

        Assert.False(cache.IsDirty);
    }

    [Fact]
    public async Task TryGet_KeyDiffersOnlyByCase_IsMiss()
    {
        // Keys are expected to be normalized by the caller (TextNormalizer.ToCacheKey); the cache is ordinal.
        var cache = await TranslationCache.LoadAsync(CachePath, CancellationToken.None);
        cache.Set("title", "başlık");

        Assert.False(cache.TryGet("TITLE", out _));
    }
}
