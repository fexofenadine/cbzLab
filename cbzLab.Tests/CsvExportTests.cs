using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Tests;

public class CsvExportTests
{
    private static ComicFileViewModel Book(string path, Dictionary<string, string> values) =>
        new(path, ArchiveFormat.Cbz, null, values, 0);

    [Fact]
    public void Writes_a_header_then_one_row_per_book()
    {
        //a real path for the platform: on linux a backslash path is one long file name, not a folder
        var one = Path.Combine(Path.GetTempPath(), "c", "Saga 1.cbz");
        var two = Path.Combine(Path.GetTempPath(), "c", "Saga 2.cbz");
        var csv = CsvExport.Build(
            new[]
            {
                Book(one, new() { ["Series"] = "Saga", ["Number"] = "1" }),
                Book(two, new() { ["Series"] = "Saga", ["Number"] = "2" }),
            },
            new[] { ("Series", "Series"), ("Number", "Issue #") });
        Assert.Equal(
            "File,Path,Series,Issue #\r\n"
            + $"Saga 1.cbz,{one},Saga,1\r\n"
            + $"Saga 2.cbz,{two},Saga,2\r\n", csv);
    }

    [Fact]
    public void A_missing_value_is_an_empty_cell()
    {
        var csv = CsvExport.Build(new[] { Book("a.cbz", new()) }, new[] { ("Writer", "Writer") });
        Assert.EndsWith("a.cbz,a.cbz,\r\n", csv);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("Brian K. Vaughan, Fiona Staples", "\"Brian K. Vaughan, Fiona Staples\"")]
    [InlineData("the \"best\" issue", "\"the \"\"best\"\" issue\"")]
    [InlineData("line one\nline two", "\"line one\nline two\"")]
    [InlineData(" padded ", "\" padded \"")]
    [InlineData("", "")]
    public void Quotes_only_what_needs_it(string value, string expected)
    {
        Assert.Equal(expected, CsvExport.Quote(value));
    }
}
