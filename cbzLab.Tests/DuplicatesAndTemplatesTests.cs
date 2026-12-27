using System.IO.Compression;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Tests;

public class DuplicatesAndTemplatesTests : IDisposable
{
    private readonly TestConfig _cfg = new();
    public void Dispose() => _cfg.Dispose();

    private static ComicFileViewModel Book(string path, int pages, params (string Tag, string Value)[] values) =>
        new(path, ArchiveFormat.Cbz, null, values.ToDictionary(v => v.Tag, v => v.Value), pages);

    [Fact]
    public void TheSamePagesMatchWhateverTheyAreCalled()
    {
        string Zip(string name, params (string Name, string Text)[] entries)
        {
            var path = _cfg.TempFile(name);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (entry, text) in entries)
            {
                using var w = new StreamWriter(zip.CreateEntry(entry).Open());
                w.Write(text);
            }
            return path;
        }
        var a = Zip("a.cbz", ("1.jpg", "one"), ("2.jpg", "two"), ("ComicInfo.xml", "<ComicInfo/>"));
        var b = Zip("b.cbz", ("x/01.jpg", "one"), ("x/02.jpg", "two"));
        var c = Zip("c.cbz", ("1.jpg", "one"), ("2.jpg", "other"));
        var archive = new ArchiveService(_cfg.Settings, _cfg.Schema, _cfg.Log);

        var group = Assert.Single(DuplicateFinder.Find(new[] { Book(a, 2), Book(b, 2), Book(c, 2) }, archive.PageSignature));

        Assert.Equal("Same pages", group.Reason);
        Assert.Equal(new[] { a, b }, group.Books.Select(f => f.Path).Order());
    }

    [Fact]
    public void TheSameIssueMatchesWithTheFullestCopyFirst()
    {
        var read = new List<string>();
        var groups = DuplicateFinder.Find(new[]
        {
            Book("a.cbz", 20, ("Series", "Spider-Man"), ("Number", "007")),
            Book("b.cbz", 24, ("Series", "Spider Man"), ("Number", "7")),
            Book("c.cbz", 25, ("Series", "Spider Man"), ("Number", "7"), ("Volume", "2")),
            Book("d.cbz", 26, ("Series", "Spider Man")),
            Book("e.cbz", 27, ("Series", "Spider Man")),
        }, p => { read.Add(p); return p; });

        Assert.Equal(new[] { "b.cbz", "a.cbz" }, Assert.Single(groups).Books.Select(f => f.Path));
        Assert.Empty(read); //no two have the same number of pages
    }

    [Fact]
    public void TemplatesAreKeptBetweenRuns()
    {
        var templates = new TemplateService(_cfg.Settings, _cfg.Log);
        Assert.True(templates.Save("Vertigo", new Dictionary<string, string> { ["Publisher"] = "DC" }));
        Assert.True(templates.Save("vertigo", new Dictionary<string, string> { ["Publisher"] = "DC", ["Imprint"] = "Vertigo" }));

        var again = new TemplateService(_cfg.Settings, _cfg.Log);
        Assert.Equal(new[] { "vertigo" }, again.Names);
        Assert.Equal("Vertigo", again.Get("VERTIGO")["Imprint"]);

        Assert.True(again.Delete("Vertigo"));
        Assert.Empty(new TemplateService(_cfg.Settings, _cfg.Log).Names);
    }
}
