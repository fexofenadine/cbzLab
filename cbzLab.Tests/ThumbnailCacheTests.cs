using cbzLab.Services;
using SkiaSharp;

namespace cbzLab.Tests;

public class ThumbnailCacheTests : IDisposable
{
    private readonly TestConfig _cfg = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cbzLabTests_thumbs_" + Guid.NewGuid().ToString("N"));
    private readonly ThumbnailCache _cache;

    public ThumbnailCacheTests()
    {
        Directory.CreateDirectory(_dir);
        _cache = new ThumbnailCache(Path.Combine(_dir, "cache"), _cfg.Log);
    }

    public void Dispose()
    {
        _cfg.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void AKeyChangesWithTheFileAndWithTheCover()
    {
        var path = Path.Combine(_dir, "a.cbz");
        File.WriteAllText(path, "one");
        var key = _cache.KeyFor(path, "", "first")!;

        Assert.Equal(key, _cache.KeyFor(path, "", "first"));
        Assert.NotEqual(key, _cache.KeyFor(path, "3", "first"));
        Assert.NotEqual(key, _cache.KeyFor(path, "", "last"));
        File.WriteAllText(path, "three");
        Assert.NotEqual(key, _cache.KeyFor(path, "", "first"));
        Assert.Null(_cache.KeyFor(path + "missing", "", "first"));
    }

    [Fact]
    public void WhatIsPutComesBack()
    {
        Assert.Null(_cache.Get("ABCDEF"));
        _cache.Put("ABCDEF", new byte[] { 1, 2, 3 });
        Assert.Equal(new byte[] { 1, 2, 3 }, _cache.Get("ABCDEF"));
    }

    [Fact]
    public void ShrinkKeepsTheShapeAndRefusesWhatIsNotAnImage()
    {
        using var page = new SKBitmap(1000, 1500);
        using var data = page.Encode(SKEncodedImageFormat.Png, 100);
        using var small = SKBitmap.Decode(ThumbnailCache.Shrink(data.ToArray()));

        Assert.Equal((200, 300), (small.Width, small.Height));
        Assert.Null(ThumbnailCache.Shrink(new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void PruneDropsTheOldestFirst()
    {
        for (var i = 0; i < 4; i++)
        {
            _cache.Put($"K{i}", new byte[100]);
            File.SetLastWriteTimeUtc(Path.Combine(_dir, "cache", $"K{i}", $"K{i}.jpg"), new DateTime(2026, 1, 1 + i));
        }
        _cache.Prune(maxBytes: 300);

        Assert.Equal(new[] { false, false, true, true }, Enumerable.Range(0, 4).Select(i => _cache.Get($"K{i}") is not null));
    }
}
