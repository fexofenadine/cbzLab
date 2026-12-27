using System.IO.Compression;
using System.Text;
using cbzLab.Services;

namespace cbzLab.Tests;

public class RearrangePagesTests : IDisposable
{
    private readonly TestConfig _cfg = new();
    private readonly CombineService _combine;
    private readonly string _source;
    private readonly string _dest;

    public RearrangePagesTests()
    {
        _combine = new CombineService(_cfg.Log, new[] { ".jpg" });
        _source = _cfg.TempFile("book.cbz");
        _dest = _cfg.TempFile("new.cbz");
        using var zip = ZipFile.Open(_source, ZipArchiveMode.Create);
        foreach (var page in new[] { "p01", "p02", "p03" })
        {
            using var w = new StreamWriter(zip.CreateEntry($"in/{page}.jpg").Open());
            w.Write(page);
        }
    }

    public void Dispose() => _cfg.Dispose();

    private List<(string Name, string Text)> Written()
    {
        using var zip = ZipFile.OpenRead(_dest);
        return zip.Entries.Select(e =>
        {
            using var r = new StreamReader(e.Open());
            return (e.FullName, r.ReadToEnd());
        }).ToList();
    }

    [Fact]
    public void RemovingAPageKeepsTheOthersNames()
    {
        var before = File.ReadAllBytes(_source);
        _combine.Rearrange(_source, _dest, new[] { "in/p01.jpg", "in/p03.jpg" }, Encoding.UTF8.GetBytes("<ComicInfo/>"));
        Assert.Equal(new[] { ("in/p01.jpg", "p01"), ("in/p03.jpg", "p03"), ("ComicInfo.xml", "<ComicInfo/>") }, Written());
        Assert.Equal(before, File.ReadAllBytes(_source));
    }

    [Fact]
    public void ANewOrderIsNumberedAfresh()
    {
        _combine.Rearrange(_source, _dest, new[] { "in/p03.jpg", "in/p01.jpg", "in/p02.jpg" }, null);
        Assert.Equal(new[] { ("p01.jpg", "p03"), ("p02.jpg", "p01"), ("p03.jpg", "p02") }, Written());
    }

    [Fact]
    public void TheOriginalIsNeverTheTarget()
    {
        Assert.Throws<ArgumentException>(() => _combine.Rearrange(_source, _source, new[] { "in/p01.jpg" }, null));
        Assert.Throws<ArgumentException>(() => _combine.Rearrange(_source, _dest, Array.Empty<string>(), null));
        Assert.Throws<InvalidOperationException>(() => _combine.Rearrange(_source, _dest, new[] { "other.jpg" }, null));
        Assert.False(File.Exists(_dest));
    }

    [Fact]
    public void PageEntriesFollowTheirPages()
    {
        var xml = Encoding.UTF8.GetBytes("<ComicInfo><Title>T</Title><Pages><Page Image=\"0\" Bookmark=\"a\"/>"
            + "<Page Image=\"1\" Type=\"Advertisement\"/><Page Image=\"2\" Type=\"FrontCover\"/></Pages></ComicInfo>");

        var text = Encoding.UTF8.GetString(ComicInfoXml.WithPages(xml, new[] { 2, 0 }));

        Assert.Equal("0", ComicInfoXml.Parse(Encoding.UTF8.GetBytes(text))[ComicInfoXml.FrontCoverTag]);
        Assert.Contains("Image=\"1\" Bookmark=\"a\"", text);
        Assert.DoesNotContain("Advertisement", text);
        Assert.DoesNotContain("<Pages", Encoding.UTF8.GetString(ComicInfoXml.WithPages(xml, new[] { 7 })));
    }

    [Fact]
    public void InsideAFolderMeansBelowItNotBesideIt()
    {
        var root = Path.Combine(_cfg.Root, "lib");
        Assert.True(PathComparison.IsWithin(root, Path.Combine(root, "a", "b.cbz")));
        Assert.True(PathComparison.IsWithin(root + Path.DirectorySeparatorChar, Path.Combine(root, "b.cbz")));
        Assert.False(PathComparison.IsWithin(root, Path.Combine(_cfg.Root, "library", "b.cbz")));
    }
}
