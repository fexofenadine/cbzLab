using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Dialogs;

//only decides which pages, in what order; AppActions writes them
public partial class EditPagesDialog : DialogBase
{
    private readonly PageThumbLoader _loader;
    private List<PageThumb>? _result;

    public EditPagesDialog()
    {
        InitializeComponent();
        _loader = new PageThumbLoader(PageList, StatusText);
        UpdateButtons();
    }

    private List<PageThumb> Selected => PageList.SelectedItems!.OfType<PageThumb>().OrderBy(_loader.Pages.IndexOf).ToList();

    //the selected pages keep their order and end up together, starting at position `to`
    private void MoveTo(int to)
    {
        var moving = Selected;
        if (moving.Count == 0)
            return;
        foreach (var page in moving)
            _loader.Pages.Remove(page);
        to = System.Math.Clamp(to, 0, _loader.Pages.Count);
        for (var i = 0; i < moving.Count; i++)
            _loader.Pages.Insert(to + i, moving[i]);

        PageList.SelectedItems!.Clear();
        foreach (var page in moving)
            PageList.SelectedItems.Add(page);
        PageList.ScrollIntoView(moving[0]);
        UpdateButtons();
    }

    private void MoveBy(int step)
    {
        if (Selected is { Count: > 0 } moving)
            MoveTo(_loader.Pages.IndexOf(moving[0]) + step);
    }

    private void OnFirst(object? sender, RoutedEventArgs e) => MoveTo(0);
    private void OnUp(object? sender, RoutedEventArgs e) => MoveBy(-1);
    private void OnDown(object? sender, RoutedEventArgs e) => MoveBy(1);
    private void OnLast(object? sender, RoutedEventArgs e) => MoveTo(int.MaxValue);
    private void OnRemove(object? sender, RoutedEventArgs e) => RemoveSelected();

    private void RemoveSelected()
    {
        var removing = Selected;
        if (removing.Count == 0)
            return;
        var next = _loader.Pages.IndexOf(removing[0]);
        foreach (var page in removing)
            _loader.Pages.Remove(page);
        if (_loader.Pages.Count > 0)
            PageList.SelectedIndex = System.Math.Min(next, _loader.Pages.Count - 1);
        UpdateButtons();
    }

    private void OnReset(object? sender, RoutedEventArgs e)
    {
        _loader.Pages.Clear();
        foreach (var page in _loader.All)
            _loader.Pages.Add(page);
        UpdateButtons();
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
            RemoveSelected();
        else if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Up or Key.Down)
            MoveBy(e.Key == Key.Up ? -1 : 1);
        else
            return;
        e.Handled = true;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        var any = PageList.SelectedItems?.Count > 0;
        foreach (var button in new[] { FirstButton, UpButton, DownButton, LastButton, RemoveButton })
            button.IsEnabled = any;
        var all = _loader.All;
        var changed = !_loader.Pages.SequenceEqual(all);
        ResetButton.IsEnabled = changed;
        SaveButton.IsEnabled = changed && _loader.Pages.Count > 0;
        if (all.Count > 0)
            StatusText.Text = _loader.Pages.Count == all.Count
                ? $"{all.Count} pages" : $"{_loader.Pages.Count} of {all.Count} pages kept";
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        _result = _loader.Pages.ToList();
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    /// <summary>The pages to keep, in their new order, or null if cancelled.</summary>
    public static async Task<List<PageThumb>?> ShowAsync(Visual owner, ComicFileViewModel file, ArchiveService archive)
    {
        var dlg = new EditPagesDialog { Title = $"Edit Pages - {file.FileName}" };
        _ = dlg._loader.LoadAsync(file.Path, archive);
        await DialogHost.ShowAsync(owner, dlg);
        dlg._loader.Clear();
        return dlg._result;
    }
}
