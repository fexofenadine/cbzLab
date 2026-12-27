using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using cbzLab.Dialogs;
using cbzLab.Models;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab;

//everything the desktop app shows, hosted by MainWindow; android has its own layout (Mobile/MobileShell)
//over the same AppActions. anything only a window can do (its size and position, closing, updating the
//app) is left to the host, through the members in the "host" section below. the toolbar, the grid view
//and the editor's field rows are in MainView.Toolbar.cs, MainView.Grid.cs and MainView.Fields.cs
[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "binds by name to cbzLab's own view models, which a partial trim keeps whole, and to registered Avalonia properties")]
public partial class MainView : UserControl
{
    //the app's actions and services, shared with the phone layout; this view only shows them
    private readonly AppActions _actions;
    private readonly LogService _log;
    private readonly SettingsService _settings;
    private readonly SchemaService _schema;
    private readonly ThemeService _theme;
    private readonly MainViewModel _viewModel;
    private ComicFileViewModel? _lastRightTappedFile;

    public MainView()
    {
        InitializeComponent();
        Dialogs.Covered = RootGrid;

        SizeChanged += (_, _) => ApplyLayoutMode();

        _actions = new AppActions(this);
        _log = _actions.Log;
        _settings = _actions.Settings;
        _schema = _actions.Schema;
        _theme = _actions.Theme;
        _viewModel = _actions.ViewModel;

        //before anything below builds ui that looks up a Th* brush (the toolbar's save dot, badge and
        //separators): looked up any earlier, they fell back to grey until the toolbar was rebuilt
        _theme.RegisterResources();
        _theme.ThemeChanged += UpdateElementTheme;
        _theme.Apply(_settings.Settings.Theme);
        _actions.RecentFilesChanged += (_, _) => BuildRecentMenu();
        _actions.SettingsApplied += (_, _) =>
        {
            BuildThemeMenu();
            RebuildToolbar();
        };
        _actions.SelectRequested += file => FileList.SelectedItem = file;
        _actions.EditRequested += SwitchToEditorForSelection;

        DataContext = _viewModel;
        FieldList.ItemTemplate = BuildFieldTemplateSelector();
        ApplyFieldColumnWidth();
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.EditorFieldsMaxWidth))
                ApplyFieldColumnWidth();
            else if (e.PropertyName is nameof(MainViewModel.CurrentFile) or nameof(MainViewModel.IsSingleFileMode)
                     or nameof(MainViewModel.IsCompactHeight))
                UpdatePageStrip();
        };
        Pages.Attach(_actions.Archive);
        Pages.CoverChosen += _actions.SetCover;
        PagesToggle.IsChecked = _settings.Settings.ShowPageStrip;
        RebuildGridColumns();
        RebuildToolbar();
        BuildRecentMenu();
        BuildLibraryMenu();

        //re-seed after the xaml-default SelectedIndex="0" already fired this handler once, before _viewModel existed
        SortCombo.SelectedIndex = _viewModel.SortMode switch
        {
            FileSortMode.SeriesNumber => 1,
            FileSortMode.ModifiedFirst => 2,
            _ => 0,
        };

        var tabIndex = _settings.Settings.RememberLastTab ? _settings.Settings.ActiveTab : 0;
        EditorTabs.SelectedIndex = tabIndex >= 0 && tabIndex < EditorTabs.ItemCount ? tabIndex : 0;

        //the light/dark variant is set on whatever hosts the view, so it waits until there is one
        AttachedToVisualTree += (_, _) => UpdateElementTheme();
        BuildThemeMenu();
    }

    //---------------------------------------------------------------- host

    //dialogs open in this view's own dialog host
    private Visual Owner => this;

    public AppActions Actions => _actions;
    public LogService Log => _log;
    public SettingsService Settings => _settings;
    public MainViewModel ViewModel => _viewModel;

    //raised by File > Quit; the host closes itself, which runs its own unsaved-changes check
    public event EventHandler? QuitRequested;

    //raised by Help > Check for Updates, which is only shown when the host can update the app
    public event EventHandler? CheckForUpdatesRequested;

    public bool UpdatesSupported
    {
        get => CheckForUpdatesItem.IsVisible;
        set
        {
            CheckForUpdatesItem.IsVisible = value;
            CheckForUpdatesSeparator.IsVisible = value;
        }
    }

    //---------------------------------------------------------------- adaptive layout

    //width decides the layout, not the device: a narrow window (a phone upright) shows the file list
    //and the editor one at a time; a wide one (a tablet, a phone on its side, the desktop) shows both
    private const double NarrowBelow = 700;
    //below this height the editor drops its cover header
    private const double CompactBelow = 480;
    private bool _narrow;
    private bool _editorOpen;
    //the editor was reached from the grid, so back returns there rather than to the list
    private bool _cameFromGrid;

    private void ApplyLayoutMode()
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        _narrow = width < NarrowBelow;
        _viewModel.IsCompactHeight = height < CompactBelow;
        //the toolbar's actions are all in the menus too, so a short screen gives its height to the fields
        ToolbarBar.IsVisible = !_viewModel.IsCompactHeight;

        //the editor can only be "open" with something to edit
        if (!_viewModel.HasSelection)
            _editorOpen = false;

        SetSplit(!_narrow);
        if (_narrow)
        {
            ListPane.IsVisible = !_editorOpen;
            EditorPane.IsVisible = _editorOpen;
        }
        else
        {
            ListPane.IsVisible = true;
            EditorPane.IsVisible = true;
        }
        PaneSplitter.IsVisible = !_narrow;
        BackToListButton.IsVisible = (_narrow && _editorOpen) || _cameFromGrid;
        BackToListButton.Content = _cameFromGrid ? "‹ Grid" : "‹ Books";
    }

    //the list beside the editor, or one pane at a time. the columns are only rebuilt when that changes,
    //so a width dragged with the splitter survives resizing the window, and comes back after a narrow spell
    private bool? _split;
    private GridLength _listWidth = new(260);

    private void SetSplit(bool split)
    {
        if (_split == split)
            return;
        if (_split == true)
            _listWidth = SplitGrid.ColumnDefinitions[0].Width;
        _split = split;
        if (split)
        {
            SplitGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition(_listWidth),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(1, GridUnitType.Star),
            };
            ListPane.SetValue(Grid.ColumnProperty, 0);
            PaneSplitter.SetValue(Grid.ColumnProperty, 1);
            EditorPane.SetValue(Grid.ColumnProperty, 2);
        }
        else
        {
            SplitGrid.ColumnDefinitions = new ColumnDefinitions("*");
            ListPane.SetValue(Grid.ColumnProperty, 0);
            EditorPane.SetValue(Grid.ColumnProperty, 0);
        }
    }

    //a tap on a book opens its editor on a narrow screen (selection alone doesn't, so opening files
    //programmatically leaves you on the list)
    private void OnFileListTapped(object? sender, TappedEventArgs e)
    {
        if (!_narrow || !_viewModel.HasSelection || _viewModel.IsBatchMode)
            return;
        _editorOpen = true;
        ApplyLayoutMode();
    }

    private void OnBackToList(object? sender, RoutedEventArgs e)
    {
        _editorOpen = false;
        if (_cameFromGrid)
        {
            _cameFromGrid = false;
            _viewModel.IsGridViewActive = true;
        }
        ApplyLayoutMode();
    }

    //opens files after start-up (a book handed over by another app)
    public Task OpenAsync(IReadOnlyList<string> paths) => _actions.OpenPathsAsync(paths.ToList());

    //writes any unsaved edits to their crash-recovery drafts now, rather than at the next timer tick
    public void FlushAutosave() => _actions.FlushAutosave();

    //the field column takes the editor's width up to this cap (none when fields fill the width)
    private void ApplyFieldColumnWidth() =>
        FieldGrid.ColumnDefinitions[0].MaxWidth = _viewModel.EditorFieldsMaxWidth;

    /// <summary>
    /// Called by the host once it's on screen, so dialogs have a window to belong to: opens any files
    /// the app was started with, then offers back unsaved edits from a session that didn't end cleanly.
    /// </summary>
    public Task OnShownAsync(IReadOnlyList<string> startupPaths) => _actions.OnShownAsync(startupPaths);

    //---------------------------------------------------------------- theme

    private void UpdateElementTheme()
    {
        if (TopLevel.GetTopLevel(this) is not { } host)
            return;
        host.RequestedThemeVariant = _theme.CurrentThemeIsLight
            ? global::Avalonia.Styling.ThemeVariant.Light
            : global::Avalonia.Styling.ThemeVariant.Dark;
    }

    //one-way binding + explicit click: TwoWay radio IsChecked didn't round-trip reliably
    private void BuildThemeMenu()
    {
        ThemeMenu.Items.Clear();
        foreach (var name in _theme.ThemeNames)
        {
            var item = new MenuItem
            {
                Header = name,
                ToggleType = MenuItemToggleType.Radio,
                GroupName = "cbzlab-themes",
                IsChecked = name == _theme.CurrentThemeName,
            };
            item.Click += (_, _) =>
            {
                _actions.ApplyTheme(name);
                BuildThemeMenu();
            };
            ThemeMenu.Items.Add(item);
        }
    }

    //---------------------------------------------------------------- opening

    private async void OnOpen(object? sender, RoutedEventArgs e) => await _actions.OpenAsync();

    private async void OnOpenFolder(object? sender, RoutedEventArgs e) => await _actions.OpenFolderAsync();

    private async void OnExtractSummaryHeader(object? sender, RoutedEventArgs e) => await _actions.ExtractSummaryHeaderAsync();

    //---------------------------------------------------------------- lazy covers

    private async void OnCoverAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not ComicFileViewModel file)
            return;
        await _actions.EnsureCoverAsync(file);
    }

    private async void OnCoverDoubleTapped(object? sender, TappedEventArgs e) =>
        await _actions.ShowCoverAsync((sender as Control)?.DataContext as ComicFileViewModel ?? _viewModel.CurrentFile);

    //the editor pane binds CurrentFile.CoverImage too, so a selected file keeps its thumbnail even
    //once its row has scrolled out of the list - otherwise the header banner would blank out
    private void OnCoverDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not ComicFileViewModel file)
            return;
        _actions.ReleaseCoverUnlessSelected(file);
    }

    private void BuildLibraryMenu()
    {
        MenuItem Item(string header, Func<Task> action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += async (_, _) =>
            {
                //closed first, as the menu may be rebuilt under it
                MainMenu.Close();
                await action();
                BuildLibraryMenu();
            };
            return item;
        }

        var folders = _settings.Settings.LibraryFolders;
        LibraryMenu.Items.Clear();
        LibraryMenu.Items.Add(Item("Look for New Books", () => _actions.RescanLibraryAsync(folders.ToList()), folders.Count > 0));
        LibraryMenu.Items.Add(Item("Add Folder…", _actions.AddLibraryFolderAsync));
        if (folders.Count > 0)
            LibraryMenu.Items.Add(new Separator());
        foreach (var folder in folders)
        {
            //a doubled underscore is one, rather than a shortcut letter
            var entry = new MenuItem { Header = folder.Replace("_", "__") };
            entry.Items.Add(Item("Look for New Books Here", () => _actions.RescanLibraryAsync(new[] { folder })));
            entry.Items.Add(Item("Forget This Folder", () => { _actions.ForgetLibraryFolder(folder); return Task.CompletedTask; }));
            LibraryMenu.Items.Add(entry);
        }
    }

    //each item is checked for existence at click time - a recent entry can go stale between sessions
    private void BuildRecentMenu()
    {
        RecentMenu.Items.Clear();
        var recents = _settings.Settings.RecentFiles;
        if (recents.Count == 0)
        {
            RecentMenu.Items.Add(new MenuItem { Header = "(empty)", IsEnabled = false });
            return;
        }

        foreach (var path in recents)
        {
            var item = new MenuItem { Header = ArchiveStorage.Current.Name(path) };
            ToolTip.SetTip(item, path);
            item.Click += async (_, _) =>
            {
                //close first: a stale entry rebuilds the menu, which detaches the clicked item and would leave it open
                MainMenu.Close();
                await _actions.OpenRecentAsync(path);
            };
            RecentMenu.Items.Add(item);
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;

    private void OnDragEnter(object? sender, DragEventArgs e) => DropOverlay.IsVisible = true;
    private void OnDragLeave(object? sender, DragEventArgs e) => DropOverlay.IsVisible = false;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        var files = e.DataTransfer.TryGetFiles();
        if (files is null)
            return;

        await _actions.OpenPathsAndFoldersAsync(files.Select(f => ArchiveStorage.IdOf(f.Path)).ToList());
    }

    //---------------------------------------------------------------- saving

    private async void OnSave(object? sender, RoutedEventArgs e) => await _actions.SaveAsync();

    private async void OnSaveAll(object? sender, RoutedEventArgs e) => await _actions.SaveAllAsync();

    private async void OnExportCsv(object? sender, RoutedEventArgs e) => await _actions.ExportCsvAsync();

    private async void OnSaveAs(object? sender, RoutedEventArgs e) => await _actions.SaveAsAsync();

    //---------------------------------------------------------------- file lifecycle (revert/remove/close)

    private async void OnRevert(object? sender, RoutedEventArgs e) => await _actions.RevertAsync();

    private async void OnRemove(object? sender, RoutedEventArgs e) =>
        await _actions.RemoveAsync(_viewModel.SelectedFiles.ToList());

    private async void OnCloseFile(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentFile is { } file)
            await _actions.RemoveAsync(new List<ComicFileViewModel> { file });
    }

    private async void OnCloseAll(object? sender, RoutedEventArgs e) =>
        await _actions.RemoveAsync(_viewModel.OpenFiles.ToList());

    //sender's DataContext is the row's own file, set by the ListBox's ItemTemplate
    private async void OnCloseFileRow(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ComicFileViewModel file)
            await _actions.RemoveAsync(new List<ComicFileViewModel> { file });
    }

    private async void OnReopenLastClosed(object? sender, RoutedEventArgs e) => await _actions.ReopenLastClosedAsync();

    //---------------------------------------------------------------- page strip

    //one-way IsChecked plus a click handler: a two-way bool? binding didn't round-trip (see slice 2)
    private void OnTogglePages(object? sender, RoutedEventArgs e)
    {
        _settings.Settings.ShowPageStrip = PagesToggle.IsChecked == true;
        _settings.Save();
        UpdatePageStrip();
    }

    //shown for one book at a time, beside its cover header; hidden, it lets go of every thumbnail
    private void UpdatePageStrip()
    {
        var show = _settings.Settings.ShowPageStrip && _viewModel.IsSingleFileMode && !_viewModel.IsCompactHeight;
        PageStripRow.IsVisible = show;
        if (show)
            Pages.Show(_viewModel.CurrentFile);
        else
            Pages.Clear();
    }
    //---------------------------------------------------------------- selection / tabs

    private async void FileList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _viewModel.SetSelection(FileList.SelectedItems!.Cast<ComicFileViewModel>());
        ApplyLayoutMode();

        //the editor header shows the current file's cover, and with lazy loading that file may
        //never have had a visible row (selected programmatically, or scrolled past too fast)
        if (_viewModel.CurrentFile is { } current)
            await _actions.EnsureCoverAsync(current);
    }

    //guards against firing before _viewModel exists (xaml-default SelectedIndex="0" fires this once during InitializeComponent)
    private void SortCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_viewModel is null)
            return;
        _viewModel.SortMode = SortCombo.SelectedIndex switch
        {
            1 => FileSortMode.SeriesNumber,
            2 => FileSortMode.ModifiedFirst,
            _ => FileSortMode.Name,
        };
    }

    //EditorTabs.SelectedIndex is the source of truth for the active tab; same early-fire guard as SortCombo above
    private void OnEditorTabsSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_viewModel is null || EditorTabs.SelectedIndex < 0)
            return;
        _viewModel.ActiveTab = SchemaService.TabOrder[EditorTabs.SelectedIndex];
    }

    //---------------------------------------------------------------- keyboard accelerators

    //Ctrl+1..5 jump to a tab, Ctrl+Tab/Ctrl+Shift+Tab cycle, F6 focuses the file list, Shift+F6 focuses search,
    //Ctrl+Z/Ctrl+Y undo and redo. a text box handles its own ctrl+z first (undoing typing), so the
    //app's undo is reached from here only when the cursor isn't in one - or always from the Edit menu
    private void OnRootGridKeyDown(object? sender, KeyEventArgs e)
    {
        var tabCount = EditorTabs.ItemCount;

        if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Z)
        {
            _viewModel.Undo();
            e.Handled = true;
        }
        else if ((e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Y)
                 || (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.Z))
        {
            _viewModel.Redo();
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key is >= Key.D1 and <= Key.D5)
        {
            var index = e.Key - Key.D1;
            if (index < tabCount)
                EditorTabs.SelectedIndex = index;
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Tab)
        {
            EditorTabs.SelectedIndex = (EditorTabs.SelectedIndex + 1) % tabCount;
            e.Handled = true;
        }
        else if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.Tab)
        {
            EditorTabs.SelectedIndex = (EditorTabs.SelectedIndex - 1 + tabCount) % tabCount;
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.F6)
        {
            FileList.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Shift && e.Key == Key.F6)
        {
            SearchBox.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
        //ctrl+a from anywhere that doesn't select text itself (after opening a folder focus is on the
        //button or menu used, not the list): selects every open file and moves focus to the list, so
        //arrows and Delete work next. a text box or the grid handles its own ctrl+a before this
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.A
                 && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not TextBox
                 && _viewModel.OpenFiles.Count > 0)
        {
            FileList.Focus(NavigationMethod.Tab);
            FileList.SelectAll();
            e.Handled = true;
        }
    }

    //attached to FileList directly so it doesn't fight text selection/deletion in a field
    private async void OnFileListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.A)
        {
            FileList.SelectAll();
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Delete)
        {
            e.Handled = true;
            await _actions.RemoveAsync(_viewModel.SelectedFiles.ToList());
        }
    }

    //right-clicking outside the current selection replaces it first
    private void OnFileListContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is ComicFileViewModel file)
        {
            _lastRightTappedFile = file;
            if (!FileList.SelectedItems!.Contains(file))
                FileList.SelectedItem = file;
        }
    }

    //disables menu items that wouldn't apply to the current selection, rather than letting them silently no-op
    private void FileContextMenu_Opening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu)
            return;
        var hasSelection = _viewModel.HasSelection;
        var singleSelection = _viewModel.SelectedFiles.Count == 1;
        var batchSelection = _viewModel.SelectedFiles.Count > 1;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.IsEnabled = (item.Header as string) switch
            {
                "Open Containing Folder" => singleSelection,
                "Copy Fields to Rest of Selection" => batchSelection,
                _ => hasSelection,
            };
        }
    }

    private void OnOpenContainingFolder(object? sender, RoutedEventArgs e)
    {
        var file = _viewModel.CurrentFile;
        if (file is null)
            return;
        try
        {
            System.Diagnostics.Process.Start(ShowInFolderCommand(file.Path));
        }
        catch (Exception ex)
        {
            _log.Warning($"Could not open containing folder for '{file.Path}': {ex.Message}");
        }
    }

    //explorer and finder can open a folder with the file picked out in it; elsewhere the folder
    //itself is opened in whatever file manager the desktop uses
    private static System.Diagnostics.ProcessStartInfo ShowInFolderCommand(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true,
            };
        }
        if (OperatingSystem.IsMacOS())
        {
            var reveal = new System.Diagnostics.ProcessStartInfo { FileName = "open", UseShellExecute = false };
            reveal.ArgumentList.Add("-R");
            reveal.ArgumentList.Add(path);
            return reveal;
        }
        return new System.Diagnostics.ProcessStartInfo
        {
            FileName = Path.GetDirectoryName(path) ?? path,
            UseShellExecute = true,
        };
    }

    //the right-clicked file is the source; every other selected file is a target
    private async void OnCopyFieldsToSelection(object? sender, RoutedEventArgs e)
    {
        var source = _lastRightTappedFile;
        var targets = _viewModel.SelectedFiles.Where(f => f != source).ToList();
        if (source is null || targets.Count == 0)
        {
            _viewModel.StatusText = "Select multiple files, then right-click one to copy its fields to the rest";
            return;
        }
        await _actions.CopyFieldsAsync(source, targets);
    }

    //---------------------------------------------------------------- menu bar

    private void OnQuit(object? sender, RoutedEventArgs e) => QuitRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Asked by the host before it closes: true when it's fine to close, after offering to save any
    /// unsaved edits. A failed save answers false, so nothing is silently lost.
    /// </summary>
    public Task<bool> ConfirmCloseAsync() => _actions.ConfirmCloseAsync();

    /// <summary>
    /// Called by the host right before an actual close (never a cancelled one): records the open tab
    /// for next time and clears crash-recovery drafts. The host saves the settings afterwards.
    /// </summary>
    public void PrepareForExit() => _actions.PrepareForExit(EditorTabs.SelectedIndex);

    //one-way binding + explicit toggle: bool?/bool TwoWay binding wasn't reliable
    private void OnToggleShowAllFields(object? sender, RoutedEventArgs e) =>
        _viewModel.ShowAllFields = !_viewModel.ShowAllFields;

    private void OnToggleShowExtraFields(object? sender, RoutedEventArgs e) =>
        _viewModel.ShowExtraFields = !_viewModel.ShowExtraFields;

    private async void OnAbout(object? sender, RoutedEventArgs e) => await _actions.AboutAsync();

    private async void OnWhatsNew(object? sender, RoutedEventArgs e) => await _actions.WhatsNewAsync();


    private void OnCheckForUpdates(object? sender, RoutedEventArgs e) =>
        CheckForUpdatesRequested?.Invoke(this, EventArgs.Empty);

    //---------------------------------------------------------------- tools

    private void OnGuessFromFilename(object? sender, RoutedEventArgs e) => _actions.GuessFromFilename();

    private async void OnAutoPageCount(object? sender, RoutedEventArgs e) => await _actions.AutoPageCountAsync();

    private async void OnViewRawXml(object? sender, RoutedEventArgs e) => await _actions.ViewRawXmlAsync();

    private async void OnCopyXml(object? sender, RoutedEventArgs e) => await _actions.CopyXmlAsync();

    private async void OnPasteXml(object? sender, RoutedEventArgs e) => await _actions.PasteXmlAsync();

    private async void OnFindReplace(object? sender, RoutedEventArgs e) => await _actions.FindReplaceAsync();

    private async void OnNumberInSequence(object? sender, RoutedEventArgs e) => await _actions.NumberInSequenceAsync();

    private async void OnFindDuplicates(object? sender, RoutedEventArgs e) => await _actions.FindDuplicatesAsync();

    private async void OnSaveTemplate(object? sender, RoutedEventArgs e) => await _actions.SaveTemplateAsync();

    private async void OnApplyTemplate(object? sender, RoutedEventArgs e) => await _actions.ApplyTemplateAsync();

    private async void OnConvertToCbz(object? sender, RoutedEventArgs e) => await _actions.ConvertToCbzAsync();

    private async void OnCheckHealth(object? sender, RoutedEventArgs e) => await _actions.CheckHealthAsync();

    private async void OnCompact(object? sender, RoutedEventArgs e) => await _actions.CompactAsync();

    private async void OnRenameFiles(object? sender, RoutedEventArgs e) => await _actions.RenameFilesAsync();

    private void OnFileMenuOpened(object? sender, RoutedEventArgs e) => SubfoldersItem.IsChecked = Settings.Settings.OpenSubfolders;

    private void OnToggleSubfolders(object? sender, RoutedEventArgs e) => _actions.ToggleOpenSubfolders();

    private void OnUndo(object? sender, RoutedEventArgs e) => _viewModel.Undo();

    private void OnRedo(object? sender, RoutedEventArgs e) => _viewModel.Redo();

    //each names the step it would act on: "Undo Find & Replace"
    private void OnEditMenuOpened(object? sender, RoutedEventArgs e)
    {
        var history = _viewModel.History;
        UndoItem.Header = history.UndoLabel is { } undo ? $"Undo {undo}" : "Undo";
        UndoItem.IsEnabled = history.CanUndo;
        RedoItem.Header = history.RedoLabel is { } redo ? $"Redo {redo}" : "Redo";
        RedoItem.IsEnabled = history.CanRedo;
    }

    private async void OnValidateAll(object? sender, RoutedEventArgs e) => await _actions.ValidateAllAsync();

    private async void OnCombineArchives(object? sender, RoutedEventArgs e) => await _actions.CombineArchivesAsync();

    private async void OnEditPages(object? sender, RoutedEventArgs e) => await _actions.EditPagesAsync();

    private async void OnTrimFooters(object? sender, RoutedEventArgs e) => await _actions.TrimFootersAsync();

    private async void OnSettings(object? sender, RoutedEventArgs e) => await _actions.SettingsAsync();

    private async void OnSearchComicVine(object? sender, RoutedEventArgs e) => await _actions.SearchComicVineAsync();
}
