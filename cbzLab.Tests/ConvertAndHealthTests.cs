using System.IO.Compression;
using System.Text;
using cbzLab.Services;
using SkiaSharp;

namespace cbzLab.Tests;

public class ConvertAndHealthTests : IDisposable
{
    private readonly TestConfig _cfg = new();
    public void Dispose() => _cfg.Dispose();

    private ArchiveService Archive => new(_cfg.Settings, _cfg.Schema, _cfg.Log);
    private List<string> Check(string path) => new ArchiveHealthService(_cfg.Log, _cfg.Schema.Constraints.ImageExtensions).Check(path);

    //noise, so there is plenty of picture left to lose when it's cut short
    private static byte[] Picture(int seed)
    {
        using var bmp = new SKBitmap(80, 120);
        var random = new Random(seed);
        for (var y = 0; y < bmp.Height; y++)
            for (var x = 0; x < bmp.Width; x++)
                bmp.SetPixel(x, y, new SKColor((uint)random.Next() | 0xFF000000));
        using var data = bmp.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private string Book(string name, params (string Name, byte[] Bytes)[] entries)
    {
        var path = _cfg.TempFile(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, bytes) in entries)
        {
            using var s = zip.CreateEntry(entry, CompressionLevel.NoCompression).Open();
            s.Write(bytes);
        }
        return path;
    }

    [Fact]
    public void ConvertingKeepsEveryFileAndTheOriginal()
    {
        var source = Book("a.cbr", ("p/1.jpg", Picture(1)), ("p/2.jpg", Picture(2)), ("ComicInfo.xml", "<ComicInfo/>"u8.ToArray()));
        var original = File.ReadAllBytes(source);
        var target = Path.ChangeExtension(source, ".cbz");

        Archive.ConvertToCbz(source, target, "<ComicInfo><Title>t</Title></ComicInfo>"u8.ToArray());

        Assert.Equal(original, File.ReadAllBytes(source));
        using var zip = ZipFile.OpenRead(target);
        Assert.Equal(new[] { "p/1.jpg", "p/2.jpg", "ComicInfo.xml" }, zip.Entries.Select(e => e.FullName));
        Assert.Equal("t", ComicInfoXml.Parse(Archive.Read(target).ComicInfoXml)["Title"]);
        Assert.Empty(Check(target));
    }

    [Fact]
    public void ConvertingNeverReplacesAFileOrLeavesHalfOfOne()
    {
        var source = Book("a.cbr", ("1.jpg", Picture(1)));
        var taken = _cfg.TempFile("a.cbz");
        File.WriteAllText(taken, "mine");
        Assert.Throws<IOException>(() => Archive.ConvertToCbz(source, taken, Array.Empty<byte>()));
        Assert.Equal("mine", File.ReadAllText(taken));

        var other = _cfg.TempFile("b.cbz");
        Assert.ThrowsAny<OperationCanceledException>(() =>
            Archive.ConvertToCbz(source, other, Array.Empty<byte>(), new CancellationToken(canceled: true)));
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(source)!).Length);
    }

    [Fact]
    public void DamageIsNamedPageByPage()
    {
        var good = Picture(1);
        var path = Book("a.cbz", ("1.jpg", good), ("2.jpg", good[..(good.Length / 2)]), ("3.jpg", "hello"u8.ToArray()),
            ("4.jpg", Array.Empty<byte>()), ("ComicInfo.xml", "<oops"u8.ToArray()), ("__MACOSX/._1.jpg", "x"u8.ToArray()));

        var problems = Check(path);

        Assert.Equal(4, problems.Count);
        Assert.Contains(problems, p => p.StartsWith("2.jpg: cut short"));
        Assert.Contains(problems, p => p.StartsWith("3.jpg: not a readable image"));
        Assert.Contains(problems, p => p.StartsWith("4.jpg: empty"));
        Assert.Contains(problems, p => p.StartsWith("ComicInfo.xml: not readable"));
    }

    [Fact]
    public void BytesChangedOnDiskFailTheirChecksum()
    {
        var picture = Picture(1);
        var path = Book("a.cbz", ("1.jpg", picture), ("2.jpg", Picture(2)));
        var bytes = File.ReadAllBytes(path);
        bytes[bytes.AsSpan().IndexOf(picture) + picture.Length / 2] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        Assert.StartsWith("1.jpg: damaged", Assert.Single(Check(path)));
    }

    [Fact]
    public void AnEmptyMislabelledOrRuinedBookIsReported()
    {
        Assert.Contains("no pages", Assert.Single(Check(Book("a.cbz", ("readme.txt", "x"u8.ToArray())))));
        Assert.Contains("ZIP archive named .cbr", Assert.Single(Check(Book("b.cbr", ("1.jpg", Picture(1))))));
        var ruined = _cfg.TempFile("c.cbz");
        File.WriteAllBytes(ruined, Encoding.ASCII.GetBytes("PK and then nothing useful"));
        Assert.Contains("can't be read at all", Assert.Single(Check(ruined)));
    }
}
