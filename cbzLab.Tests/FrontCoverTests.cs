using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Tests;

//the page strip's "Set as Cover": a FrontCover mark in <Pages>, carried as the @FrontCover pseudo-value
public class FrontCoverTests : IDisposable
{
    private readonly TestConfig _cfg = new();
    public void Dispose() => _cfg.Dispose();

    private const string Tag = ComicInfoXml.FrontCoverTag;

    private static byte[] Raw(string xml) => Encoding.UTF8.GetBytes(xml);

    private static XElement Built(string original, string cover) =>
        XDocument.Parse(Encoding.UTF8.GetString(ComicInfoXml.Build(Raw(original), new Dictionary<string, string> { [Tag] = cover }))).Root!;

    private static List<(string Image, string? Type)> PagesOf(XElement root) =>
        root.Element("Pages")?.Elements("Page").Select(p => ((string)p.Attribute("Image")!, (string?)p.Attribute("Type"))).ToList() ?? new();

    [Fact]
    public void Parse_ReadsTheFrontCoverPage_EvenAmongOtherTypes()
    {
        var values = ComicInfoXml.Parse(Raw("""<ComicInfo><Series>S</Series><Pages><Page Image="0" Type="Story" /><Page Image="2" Type="Story FrontCover" ImageWidth="900" /></Pages></ComicInfo>"""));
        Assert.Equal("2", values[Tag]);
        Assert.False(values.ContainsKey("Pages"));
    }

    [Fact]
    public void Parse_NoFrontCover_GivesNoValue()
    {
        var values = ComicInfoXml.Parse(Raw("""<ComicInfo><Pages><Page Image="0" /></Pages></ComicInfo>"""));
        Assert.False(values.ContainsKey(Tag));
    }

    [Fact]
    public void Build_NoPagesYet_AddsAMinimalEntryInSchemaOrder()
    {
        var root = Built("<ComicInfo><Series>S</Series><AgeRating>Teen</AgeRating><CommunityRating>4</CommunityRating></ComicInfo>", "3");
        Assert.Equal(new[] { ("3", (string?)"FrontCover") }, PagesOf(root));
        var names = root.Elements().Select(e => e.Name.LocalName).ToList();
        Assert.Equal(names.IndexOf("AgeRating") + 1, names.IndexOf("Pages"));
    }

    [Fact]
    public void Build_MovesTheMark_KeepingEveryOtherAttribute()
    {
        var root = Built("""<ComicInfo><Pages><Page Image="0" Type="FrontCover" ImageWidth="800" /><Page Image="1" Type="Story" ImageWidth="900" /><Page Image="4" Type="Advertisement" /></Pages></ComicInfo>""", "1");
        var pages = root.Element("Pages")!.Elements("Page").ToList();
        Assert.Equal(3, pages.Count);
        Assert.Null(pages[0].Attribute("Type"));
        Assert.Equal("800", (string?)pages[0].Attribute("ImageWidth"));
        Assert.Equal("FrontCover Story", (string?)pages[1].Attribute("Type"));
        Assert.Equal("900", (string?)pages[1].Attribute("ImageWidth"));
        Assert.Equal("Advertisement", (string?)pages[2].Attribute("Type"));
    }

    [Fact]
    public void Build_NewEntryGoesInImageOrder()
    {
        var root = Built("""<ComicInfo><Pages><Page Image="0" Type="Story" /><Page Image="5" Type="Story" /></Pages></ComicInfo>""", "2");
        Assert.Equal(new[] { "0", "2", "5" }, PagesOf(root).Select(p => p.Image));
    }

    [Fact]
    public void Build_Clearing_DropsOnlyWhatWeWouldHaveAdded()
    {
        //our own minimal entry goes, and the Pages it leaves empty with it
        var root = Built("""<ComicInfo><Series>S</Series><Pages><Page Image="3" Type="FrontCover" /></Pages></ComicInfo>""", "");
        Assert.Null(root.Element("Pages"));

        //an entry with other facts keeps them
        root = Built("""<ComicInfo><Pages><Page Image="0" Type="FrontCover Story" ImageWidth="800" /></Pages></ComicInfo>""", "");
        Assert.Equal(new[] { ("0", (string?)"Story") }, PagesOf(root));
    }

    [Fact]
    public void Build_UnchangedChoice_LeavesPagesExactlyAsTheyWere()
    {
        const string original = """<ComicInfo><Pages><Page Image="2" Type="FrontCover" Bookmark="x" /><Page Image="0" Type="FrontCover" /></Pages></ComicInfo>""";
        var root = Built(original, "2");
        Assert.True(XNode.DeepEquals(XDocument.Parse(original).Root!.Element("Pages"), root.Element("Pages")));
    }

    [Fact]
    public void FrontCover_IsNotAField()
    {
        Assert.False(_cfg.Schema.RegisterExtraTag(Tag));
        Assert.Null(_cfg.Schema.GetField(Tag));
    }

    [Fact]
    public void SetValue_DirtiesAndReverts_AndRaisesCoverChoice()
    {
        var raw = Raw("<ComicInfo><Series>S</Series></ComicInfo>");
        var file = new ComicFileViewModel("x.cbz", ArchiveFormat.Cbz, raw, ComicInfoXml.Parse(raw), 0);
        var raised = 0;
        file.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ComicFileViewModel.CoverChoice)) raised++; };

        file.SetValue(Tag, "4");
        Assert.True(file.IsDirty);
        Assert.Equal("4", file.CoverChoice);
        Assert.Contains("FrontCover", Encoding.UTF8.GetString(ComicInfoXml.Build(file.RawXml, file.BuildWriteValues())));

        file.RevertField(Tag);
        Assert.False(file.IsDirty);
        Assert.Equal("", file.CoverChoice);
        Assert.Equal(2, raised);
    }

    private string Zip(string xml, params string[] pages)
    {
        var path = _cfg.TempFile($"{Guid.NewGuid():N}.cbz");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var page in pages)
        {
            using var s = zip.CreateEntry(page).Open();
            s.Write(Encoding.UTF8.GetBytes(page));
        }
        using (var s = zip.CreateEntry("ComicInfo.xml").Open())
            s.Write(Encoding.UTF8.GetBytes(xml));
        return path;
    }

    [Fact]
    public void ArchiveCover_HonoursTheMarkedPage_AndAnUnsavedChoice()
    {
        var path = Zip("""<ComicInfo><Pages><Page Image="1" Type="FrontCover" /></Pages></ComicInfo>""", "p10.jpg", "p2.jpg", "p1.jpg");
        var archive = new ArchiveService(_cfg.Settings, _cfg.Schema, _cfg.Log);

        //natural order is p1, p2, p10: Image 1 is p2
        Assert.Equal("p2.jpg", Encoding.UTF8.GetString(archive.Read(path).CoverBytes!));
        using var stream = File.OpenRead(path);
        Assert.Equal("p2.jpg", Encoding.UTF8.GetString(archive.ReadStreaming(stream, true, ArchiveFormat.Cbz).CoverBytes!));
        Assert.Equal("p10.jpg", Encoding.UTF8.GetString(archive.ReadCoverBytes(path, "2")!));
        Assert.Equal("p1.jpg", Encoding.UTF8.GetString(archive.ReadCoverBytes(path, "")!));
        //out of range falls back to the default
        Assert.Equal("p1.jpg", Encoding.UTF8.GetString(archive.ReadCoverBytes(path, "9")!));
    }

    [Fact]
    public void ListPages_AndReadPages_AgreeOnPageOrder()
    {
        var path = Zip("<ComicInfo/>", "p10.jpg", "__MACOSX/._p1.jpg", "p2.jpg", "notes.txt", "p1.jpg");
        var archive = new ArchiveService(_cfg.Settings, _cfg.Schema, _cfg.Log);

        Assert.Equal(new[] { "p1.jpg", "p2.jpg", "p10.jpg" }, archive.ListPages(path));

        var read = new List<(string, string)>();
        archive.ReadPages(path, (key, bytes) => read.Add((key, Encoding.UTF8.GetString(bytes))), CancellationToken.None);
        Assert.Equal(new[] { ("p1.jpg", "p1.jpg"), ("p2.jpg", "p2.jpg"), ("p10.jpg", "p10.jpg") }, read);
    }

    [Fact]
    public void ReadPages_StopsWhenCancelled()
    {
        var path = Zip("<ComicInfo/>", "1.jpg", "2.jpg", "3.jpg");
        var archive = new ArchiveService(_cfg.Settings, _cfg.Schema, _cfg.Log);
        using var cts = new CancellationTokenSource();
        var seen = 0;
        Assert.Throws<OperationCanceledException>(() =>
            archive.ReadPages(path, (_, _) => { if (++seen == 1) cts.Cancel(); }, cts.Token));
        Assert.Equal(1, seen);
    }
}
