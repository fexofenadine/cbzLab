using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace cbzLab.Services;

/// <summary>
/// Cover thumbnails kept on local disk between runs. The key covers the file's size and write time and
/// which page is the cover, so a changed book simply misses; nothing has to be invalidated.
/// </summary>
public class ThumbnailCache
{
    public const string FolderName = "thumbnails";
    private const int Width = 200;
    private const long MaxBytes = 100L * 1024 * 1024;

    private readonly string _dir;
    private readonly LogService _log;

    public ThumbnailCache(string dir, LogService log)
    {
        _dir = dir;
        _log = log;
    }

    /// <summary>Null when the storage can't say when the file changed, so nothing about it can be cached.</summary>
    public string? KeyFor(string path, string coverChoice, string coverSource)
    {
        try
        {
            var (length, modified) = ArchiveStorage.Current.Stat(path);
            if (length is null || modified is null)
                return null;
            var id = $"{PathComparison.Key(path)}|{length}|{modified.Value.ToUniversalTime().Ticks}|{coverChoice}|{coverSource}";
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..40];
        }
        catch
        {
            return null;
        }
    }

    private string PathFor(string key) => Path.Combine(_dir, key[..2], key + ".jpg");

    public byte[]? Get(string key)
    {
        try
        {
            var path = PathFor(key);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch
        {
            return null;
        }
    }

    public void Put(string key, byte[] jpeg)
    {
        try
        {
            var path = PathFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            //finished before it has its real name, so a half-written one is never read back
            var temp = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(temp, jpeg);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            _log.Warning($"Could not cache a thumbnail: {ex.Message}");
        }
    }

    /// <summary>A jpeg at thumbnail width, or null for something that isn't a readable image.</summary>
    public static byte[]? Shrink(byte[] image)
    {
        try
        {
            using var full = SKBitmap.Decode(image);
            if (full is null || full.Width == 0)
                return null;
            var width = Math.Min(Width, full.Width);
            var size = new SKImageInfo(width, Math.Max(1, (int)((long)full.Height * width / full.Width)));
            using var small = full.Resize(size, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            using var data = small?.Encode(SKEncodedImageFormat.Jpeg, 85);
            return data?.ToArray();
        }
        catch
        {
            return null;
        }
    }

    public void Prune(long maxBytes = MaxBytes)
    {
        try
        {
            if (!Directory.Exists(_dir))
                return;
            var files = new DirectoryInfo(_dir).GetFiles("*", SearchOption.AllDirectories)
                .OrderBy(f => f.LastWriteTimeUtc).ToList();
            var total = files.Sum(f => f.Length);
            //down to three quarters, so it isn't back over the limit straight away
            foreach (var file in total > maxBytes ? files : new List<FileInfo>())
            {
                if (total <= maxBytes / 4 * 3)
                    break;
                total -= file.Length;
                file.Delete();
            }
        }
        catch (Exception ex)
        {
            _log.Warning($"Could not tidy the thumbnail cache: {ex.Message}");
        }
    }
}
