using System.Text;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Tests;

//ways an edit used to be lost, or a save to fail, without the user doing anything wrong
public class EditLossTests : IDisposable
{
    private readonly TestConfig _cfg = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cbzLabTests_loss_" + Guid.NewGuid().ToString("N"));

    public EditLossTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _cfg.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static ComicFileViewModel Book() =>
        new("x.cbz", ArchiveFormat.Cbz, null, new Dictionary<string, string> { ["Writer"] = "BKV" }, 1);

    [Fact]
    public void AnEditMadeWhileASaveRunsStaysUnsaved()
    {
        var book = Book();
        book.SetValue("Title", "one");
        book.SetValue("Writer", "");
        var written = book.BuildWriteValues();
        var xml = ComicInfoXml.Build(null, written);

        book.SetValue("Title", "two");
        book.MarkSaved(xml, written: written);

        Assert.True(book.IsDirty);
        Assert.Equal("two", book.GetValue("Title"));
        book.RevertField("Title");
        Assert.Equal("one", book.GetValue("Title"));
        Assert.False(book.IsDirty);
    }

    [Theory]
    [InlineData("a\u0001b", "ab")]
    [InlineData("tab\tand\nline", "tab\tand\nline")]
    [InlineData("\U0001F600 kept", "\U0001F600 kept")]
    [InlineData("\0\U0001F600", "\U0001F600")]
    public void CharactersXmlCannotHoldAreDropped(string value, string expected)
    {
        var xml = ComicInfoXml.Build(null, new Dictionary<string, string> { ["Title"] = value });

        Assert.Equal(expected, ComicInfoXml.Parse(xml)["Title"].Replace("\r\n", "\n"));
    }

    //not a theory case: an attribute stores its strings as utf-8, which can't hold half a pair
    [Fact]
    public void HalfASurrogatePairIsDropped() =>
        Assert.Equal("half", ComicInfoXml.WithoutInvalidChars("half" + (char)0xD83D));

    [Fact]
    public async Task ASaveWaitsForAReaderToFinish()
    {
        var path = Path.Combine(_dir, "book.cbz");
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
            zip.CreateEntry("1.jpg");

        var reader = File.OpenRead(path);
        var save = Task.Run(() => ZipTailSave.TrySave(path, Encoding.UTF8.GetBytes("<ComicInfo/>"), Path.Combine(_dir, "j"), _cfg.Log));
        await Task.Delay(300);
        Assert.False(save.IsCompleted);
        reader.Dispose();

        Assert.True(await save);
    }

    //page entries, attributes and comments aren't fields, so hand edits to them used to be dropped
    [Fact]
    public void HandEditsOutsideTheFieldsAreKept()
    {
        var raw = Encoding.UTF8.GetBytes("<ComicInfo><Title>a</Title><Pages><Page Image=\"0\" /></Pages></ComicInfo>");
        var book = new ComicFileViewModel("x.cbz", ArchiveFormat.Cbz, raw, ComicInfoXml.Parse(raw), 1);
        const string edited = "<ComicInfo><!--mine--><Title>b</Title><Pages><Page Image=\"0\" Bookmark=\"here\" /></Pages></ComicInfo>";

        book.ReplaceCurrentValues(ComicInfoXml.FromEdited(raw, edited, out _)!);
        book.SetValue("Series", "S");
        var written = book.BuildWriteValues();
        var xml = ComicInfoXml.Build(book.RawXml, written);
        book.MarkSaved(xml, written: written);

        var text = Encoding.UTF8.GetString(xml);
        Assert.Contains("<!--mine-->", text);
        Assert.Contains("Bookmark=\"here\"", text);
        Assert.Contains("<Title>b</Title>", text);
        Assert.Contains("<Series>S</Series>", text);
        Assert.False(book.IsDirty);
        Assert.Equal("", book.GetValue(ComicInfoXml.EditedXmlTag));
    }

    [Fact]
    public void HandEditsToFieldsAloneAreOrdinaryEdits()
    {
        var raw = Encoding.UTF8.GetBytes("<ComicInfo><Title>a</Title><Year>1990</Year></ComicInfo>");
        var values = ComicInfoXml.FromEdited(raw, "<ComicInfo>\n  <Title>b</Title>\n</ComicInfo>", out _);

        Assert.Equal(new Dictionary<string, string> { ["Title"] = "b" }, values);
        Assert.Null(ComicInfoXml.FromEdited(raw, "<html><Title>b</Title></html>", out var problem));
        Assert.Contains("ComicInfo", problem);
    }

    [Fact]
    public void AMissingFileIsNotWaitedFor()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<FileNotFoundException>(() => FileRetry.WhileInUse(() => File.OpenRead(Path.Combine(_dir, "nope"))));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2));
    }
}
