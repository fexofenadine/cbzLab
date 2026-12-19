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
        Assert.Equal(new[] { "Open", "OpenFolder", "Save", "GridView" }, s.ToolbarButtons);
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
    public void A_toolbar_without_Open_gets_it_first()
    {
        var s = new AppSettings { ToolbarButtons = new() { "Save" }, ToolbarVersion = 0 };
        SettingsService.UpgradeToolbar(s);
        Assert.Equal(new[] { "OpenFolder", "Save" }, s.ToolbarButtons);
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
