using System.Linq;
using cbzLab.Models;
using cbzLab.Services;

namespace cbzLab.Tests;

public class ToolbarUpgradeTests
{
    [Fact]
    public void An_old_settings_file_gets_Open_Folder_right_of_Open()
    {
        var s = new AppSettings { ToolbarButtons = new() { "Open", "Save", "GridView" }, ToolbarVersion = 0 };
        SettingsService.UpgradeToolbar(s);
        Assert.Equal(1, s.ToolbarButtons.IndexOf("OpenFolder"));
        Assert.Equal("Open", s.ToolbarButtons[0]);
        Assert.Equal(SettingsService.CurrentToolbarVersion, s.ToolbarVersion);
    }

    [Fact]
    public void A_new_install_already_has_it_and_gets_no_duplicate()
    {
        var s = new AppSettings();
        SettingsService.UpgradeToolbar(s);
        Assert.Single(s.ToolbarButtons, b => b == "OpenFolder");
        Assert.Equal(1, s.ToolbarButtons.IndexOf("OpenFolder"));
    }

    [Fact]
    public void Removing_it_after_the_upgrade_sticks()
    {
        var s = new AppSettings { ToolbarButtons = new() { "Open", "Save" }, ToolbarVersion = 1 };
        SettingsService.UpgradeToolbar(s);
        Assert.DoesNotContain("OpenFolder", s.ToolbarButtons);
    }

    [Fact]
    public void An_older_toolbar_gains_every_default_button_in_default_order()
    {
        var s = new AppSettings { ToolbarButtons = new() { "Open", "Save", "GridView" }, ToolbarVersion = 1 };
        SettingsService.UpgradeToolbar(s);
        Assert.Equal(new[] { "Open", "Save" }, s.ToolbarButtons.Where(b => b is "Open" or "Save"));
        foreach (var id in new AppSettings().ToolbarButtons.Where(b => b != "OpenFolder"))
            Assert.Contains(id, s.ToolbarButtons);
        //ViewXml lands before Grid View, as in the default order
        Assert.True(s.ToolbarButtons.IndexOf("ViewXml") < s.ToolbarButtons.IndexOf("GridView"));
        Assert.True(s.ToolbarButtons.IndexOf("Combine") < s.ToolbarButtons.IndexOf("TrimFooters"));
    }

    [Fact]
    public void Every_default_button_is_in_the_catalog_and_has_an_icon()
    {
        foreach (var id in new AppSettings().ToolbarButtons)
            Assert.True(ToolbarIcons.PathData.ContainsKey(id), id);
    }

    [Fact]
    public void A_toolbar_without_Open_gets_Open_and_Open_Folder_first()
    {
        var s = new AppSettings { ToolbarButtons = new() { "Save" }, ToolbarVersion = 0 };
        SettingsService.UpgradeToolbar(s);
        Assert.Equal(new[] { "Open", "OpenFolder", "Save" }, s.ToolbarButtons.Take(3));
    }

    [Fact]
    public void The_version_survives_a_save_and_load()
    {
        using var cfg = new TestConfig();
        cfg.Settings.Settings.ToolbarButtons.Remove("OpenFolder");
        cfg.Settings.Save();
        var second = new SettingsService(cfg.Log, cfg.ConfigDir);
        Assert.DoesNotContain("OpenFolder", second.Settings.ToolbarButtons);
    }
}
