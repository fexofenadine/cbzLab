using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using cbzLab.ViewModels;

namespace cbzLab;

//the grid view: its columns, its menu, and the way into the editor from it
public partial class MainView
{
    private void OnToggleGridView(object? sender, RoutedEventArgs e)
    {
        _viewModel.IsGridViewActive = !_viewModel.IsGridViewActive;
        _cameFromGrid = false;
        ApplyLayoutMode();
    }

    private async void OnChooseColumns(object? sender, RoutedEventArgs e)
    {
        if (await _actions.ChooseColumnsAsync())
            RebuildGridColumns();
    }


    //each column reads its tag's value from the row's book (see FieldUi.ValueBinding)
    //dirty indicator, Size, Modified - the fixed columns declared in MainView.axaml
    private const int FixedGridColumnCount = 3;

    private void RebuildGridColumns()
    {
        while (ComicsGrid.Columns.Count > FixedGridColumnCount)
            ComicsGrid.Columns.RemoveAt(ComicsGrid.Columns.Count - 1);

        foreach (var tag in _settings.Settings.GridColumns)
        {
            var label = _schema.GetField(tag)?.Label ?? tag;
            ComicsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = label,
                Binding = FieldUi.ValueBinding(tag),
            });
        }
    }

    private void OnGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ComicsGrid.SelectedItem is ComicFileViewModel file)
            SwitchToEditorForSelection(new[] { file });
    }

    private void GridContextMenu_Opening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var count = ComicsGrid.SelectedItems.Count;
        GridEditMenuItem.Header = count > 1 ? $"Edit {count} Books in Batch Editor" : "Edit This Book";
        GridEditMenuItem.IsEnabled = count > 0;
    }

    //without this, right-clicking a column header shows our row Edit/Choose-Columns menu
    //instead of falling through to the header's own sort/filter options
    private void OnGridContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (IsWithinColumnHeader(e.Source as Visual))
            e.Handled = true;
    }

    private static bool IsWithinColumnHeader(Visual? element)
    {
        while (element is not null)
        {
            if (element is DataGridColumnHeader)
                return true;
            element = element.GetVisualParent();
        }
        return false;
    }

    private void OnGridEditSelection(object? sender, RoutedEventArgs e)
    {
        var files = ComicsGrid.SelectedItems.Cast<ComicFileViewModel>().ToList();
        if (files.Count > 0)
            SwitchToEditorForSelection(files);
    }

    private void SwitchToEditorForSelection(IEnumerable<ComicFileViewModel> files)
    {
        _viewModel.IsGridViewActive = false;
        FileList.SelectedItems!.Clear();
        foreach (var file in files)
            FileList.SelectedItems!.Add(file);
        //a way back to the grid, and on a narrow screen the editor itself rather than the list
        _cameFromGrid = true;
        _editorOpen = true;
        ApplyLayoutMode();
    }
}
