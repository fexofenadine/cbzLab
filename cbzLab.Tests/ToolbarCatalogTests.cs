using cbzLab.Models;

namespace cbzLab.Tests;

public class ToolbarCatalogTests
{
    //ids are written in three places: the catalogue, its icons, and the default toolbar in AppSettings
    [Fact]
    public void EveryButtonHasAnIconAndEveryDefaultButtonExists()
    {
        var ids = MainView.ToolbarCatalog.Select(b => b.Id).ToList();

        Assert.Equal(ids.Distinct(), ids);
        Assert.Empty(ids.Except(ToolbarIcons.PathData.Keys));
        Assert.Empty(new AppSettings().ToolbarButtons.Except(ids));
        Assert.All(MainView.ToolbarCatalog, b => Assert.InRange(b.Group, 0, MainView.ToolbarGroupTitles.Length - 1));
    }
}
