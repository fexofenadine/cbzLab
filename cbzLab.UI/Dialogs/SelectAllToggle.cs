using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace cbzLab.Dialogs;

//keeps a "select all" checkbox in step with a list of checkboxes: ticked when every one is, empty
//when none are, and the standard indeterminate mark when it's a mix. clicking it ticks everything
//unless everything is already ticked, in which case it clears everything - the mixed state is only
//ever shown, never reached by clicking
public sealed class SelectAllToggle
{
    private readonly CheckBox _master;
    private readonly List<CheckBox> _boxes = new();
    private bool _updating;

    public SelectAllToggle(CheckBox master)
    {
        _master = master;
        _master.Click += OnMasterClick;
        Refresh();
    }

    public void Add(CheckBox box)
    {
        _boxes.Add(box);
        box.IsCheckedChanged += OnBoxChanged;
        Refresh();
    }

    //the master's state from the boxes: null is the indeterminate mark
    public static bool? StateOf(IEnumerable<bool> ticked)
    {
        var list = ticked.ToList();
        if (list.Count == 0 || list.All(t => !t)) return false;
        return list.All(t => t) ? true : null;
    }

    private void Refresh()
    {
        _master.IsEnabled = _boxes.Count > 0;
        _master.IsChecked = StateOf(_boxes.Select(b => b.IsChecked == true));
    }

    private void OnBoxChanged(object? sender, RoutedEventArgs e)
    {
        if (!_updating) Refresh();
    }

    private void OnMasterClick(object? sender, RoutedEventArgs e)
    {
        //decided from the boxes, not from the master's own just-toggled state
        var tickAll = !_boxes.All(b => b.IsChecked == true);
        _updating = true;
        foreach (var box in _boxes) box.IsChecked = tickAll;
        _updating = false;
        Refresh();
    }
}
