using Avalonia.Controls;
using Avalonia.Interactivity;
using cbzLab.Dialogs;

namespace cbzLab.Tests;

public class SelectAllToggleTests
{
    private static (CheckBox Master, List<CheckBox> Boxes, SelectAllToggle Toggle) Make(params bool[] ticked)
    {
        var master = new CheckBox();
        var toggle = new SelectAllToggle(master);
        var boxes = ticked.Select(t => new CheckBox { IsChecked = t }).ToList();
        foreach (var b in boxes) toggle.Add(b);
        return (master, boxes, toggle);
    }

    private static void Click(CheckBox master) => master.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public void StateOf_reports_all_none_and_mixed()
    {
        Assert.True(SelectAllToggle.StateOf(new[] { true, true }));
        Assert.False(SelectAllToggle.StateOf(new[] { false, false }));
        Assert.Null(SelectAllToggle.StateOf(new[] { true, false }));
        Assert.False(SelectAllToggle.StateOf(Array.Empty<bool>()));
    }

    [Fact]
    public void Master_starts_in_step_with_the_boxes()
    {
        Assert.True(Make(true, true).Master.IsChecked);
        Assert.False(Make(false, false).Master.IsChecked);
        Assert.Null(Make(true, false, true).Master.IsChecked);
    }

    [Fact]
    public void Clicking_when_mixed_ticks_everything()
    {
        var (master, boxes, _) = Make(true, false, true);
        Click(master);
        Assert.All(boxes, b => Assert.True(b.IsChecked));
        Assert.True(master.IsChecked);
    }

    [Fact]
    public void Clicking_when_empty_ticks_everything()
    {
        var (master, boxes, _) = Make(false, false);
        Click(master);
        Assert.All(boxes, b => Assert.True(b.IsChecked));
        Assert.True(master.IsChecked);
    }

    [Fact]
    public void Clicking_when_full_clears_everything()
    {
        var (master, boxes, _) = Make(true, true, true);
        Click(master);
        Assert.All(boxes, b => Assert.False(b.IsChecked));
        Assert.False(master.IsChecked);
    }

    [Fact]
    public void Changing_one_box_updates_the_master()
    {
        var (master, boxes, _) = Make(true, true);
        boxes[1].IsChecked = false;
        Assert.Null(master.IsChecked);
        boxes[0].IsChecked = false;
        Assert.False(master.IsChecked);
        boxes[0].IsChecked = true;
        boxes[1].IsChecked = true;
        Assert.True(master.IsChecked);
    }

    [Fact]
    public void Master_is_disabled_with_no_boxes()
    {
        var master = new CheckBox();
        _ = new SelectAllToggle(master);
        Assert.False(master.IsEnabled);
    }
}
