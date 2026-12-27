using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Tests;

public class ListFilterTests : IDisposable
{
    private readonly TestConfig _cfg = new();
    public void Dispose() => _cfg.Dispose();

    private MainViewModel View() =>
        new(_cfg.Schema, _cfg.Settings, _cfg.Validation, new RecentValuesService(_cfg.Settings, _cfg.Log));

    private static ComicFileViewModel Book(string name, params (string Tag, string Value)[] values) =>
        new(name, ArchiveFormat.Cbz, null, values.ToDictionary(v => v.Tag, v => v.Value), 1);

    private static ListFilter Named(string label) => ListFilter.All.Single(f => f.Label == label);

    [Fact]
    public void ABookBeingFilledInStaysListedUntilTheFilterIsChosenAgain()
    {
        var vm = View();
        var (bare, done) = (Book("a.cbz"), Book("b.cbz", ("Series", "S")));
        vm.AddFiles(new[] { bare, done });

        vm.ListFilter = Named("No series");
        Assert.Equal(new[] { bare }, vm.DisplayedFiles);

        vm.SetSelection(new[] { bare });
        bare.SetValue("Series", "T");
        Assert.Equal(new[] { bare }, vm.DisplayedFiles);

        vm.ListFilter = ListFilter.Everything;
        Assert.Equal(2, vm.DisplayedFiles.Count);
        vm.ListFilter = Named("No series");
        Assert.Empty(vm.DisplayedFiles);
    }

    [Fact]
    public void BooksWithProblemsAndUnsavedOnesCanBeListed()
    {
        var vm = View();
        var (wrong, edited) = (Book("a.cbz", ("PageCount", "many")), Book("b.cbz"));
        vm.AddFiles(new[] { wrong, edited });
        edited.SetValue("Title", "x");

        vm.ListFilter = Named("With problems");
        Assert.Equal(new[] { wrong }, vm.DisplayedFiles);
        vm.ListFilter = Named("Unsaved");
        Assert.Equal(new[] { edited }, vm.DisplayedFiles);
    }

    [Fact]
    public void NumberingFollowsFileNamesTheWayPeopleCount()
    {
        var plan = SequenceNumbering.Plan(new[] { Book("v 10.cbz"), Book("v 2.cbz"), Book("v 1.cbz") }, 5);

        Assert.Equal(new[] { ("v 1.cbz", "5"), ("v 2.cbz", "6"), ("v 10.cbz", "7") }, plan.Select(p => (p.File.FileName, p.Number)));
    }
}
