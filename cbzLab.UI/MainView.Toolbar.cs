using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using cbzLab.Dialogs;
using cbzLab.ViewModels;

namespace cbzLab;

//the toolbar: what can be on it, and drawing the buttons chosen
public partial class MainView
{
    //one toolbar button. Text is the short form shown without icons; Toggles names the view-model property
    //a two-state button follows; ShownWhen the one that decides whether the button is there at all
    internal sealed record ToolbarItem(string Id, string Label, int Group, string Text, string Tip,
        Func<MainView, EventHandler<RoutedEventArgs>> Click, string? Toggles = null, string? ShownWhen = null);

    //every button, in the order the customise dialog offers them; AppSettings.ToolbarButtons holds the ids
    //in use. Group indexes ToolbarGroupTitles, which caption each run of buttons
    internal static readonly ToolbarItem[] ToolbarCatalog =
    {
        new("Open", "Open…", 0, "Open…", "Open archives", v => v.OnOpen),
        new("OpenFolder", "Open Folder…", 0, "Open Folder…", "Open every archive in a folder", v => v.OnOpenFolder),
        new("Save", "Save", 0, "Save", "Save the selected file(s) in place", v => v.OnSave),
        new("SaveAll", "Save All", 0, "Save All", "Save every file with unsaved changes", v => v.OnSaveAll),
        new("Remove", "Remove", 0, "Remove", "Remove the selected file(s) from the list (not from disk)", v => v.OnRemove),
        new("Revert", "Revert", 0, "Revert", "Discard edits on the current file and reload from disk", v => v.OnRevert),
        new("Undo", "Undo", 1, "Undo", "Undo the last change to field values", v => v.OnUndo),
        new("Redo", "Redo", 1, "Redo", "Redo the change last undone", v => v.OnRedo),
        new("CopyXml", "Copy XML", 1, "Copy XML", "Copy the current file's ComicInfo.xml to the clipboard", v => v.OnCopyXml),
        new("PasteXml", "Paste XML", 1, "Paste XML", "Replace the current file's metadata from clipboard XML", v => v.OnPasteXml),
        new("SearchComicVine", "Search ComicVine…", 2, "Search ComicVine…",
            "Search ComicVine for this file's series and issue", v => v.OnSearchComicVine,
            ShownWhen: nameof(MainViewModel.OnlineLookupEnabled)),
        new("GuessFromFilename", "Guess from Filename", 2, "Guess from Filename",
            "Fill empty Series/Number/Volume/Year fields from the filename and folder", v => v.OnGuessFromFilename),
        new("ExtractSummaryHeader", "Extract Publisher/Year from Summary", 2, "Extract Pub/Year",
            "Move a \"Publisher - Year\" line from the top of the summary into those fields", v => v.OnExtractSummaryHeader),
        new("AutoPageCount", "Auto Page Count", 2, "Page Count",
            "Count the pages of the selected file(s) and fill in Page Count", v => v.OnAutoPageCount),
        new("FindReplace", "Find & Replace…", 2, "Find & Replace…",
            "Replace text in one field or all of them, across the selected files", v => v.OnFindReplace),
        new("RenameFiles", "Rename Files from Metadata…", 2, "Rename Files…",
            "Rename the selected files from their metadata, such as Series #Number (Year)", v => v.OnRenameFiles),
        new("Combine", "Combine Archives…", 3, "Combine…",
            "Join the selected archives into one new CBZ (for reassembling a split TPB)", v => v.OnCombineArchives),
        new("TrimFooters", "Trim Branding Footers…", 3, "Trim Footers…",
            "Find and cut the branding strip some sources add to the bottom of pages", v => v.OnTrimFooters),
        new("AllFields", "All Fields", 4, "All Fields", "Show all fields, including empty ones", v => v.OnToggleShowAllFields,
            Toggles: nameof(MainViewModel.ShowAllFields)),
        new("Extras", "Extras", 4, "Extras", "Show unofficial/extra fields", v => v.OnToggleShowExtraFields,
            Toggles: nameof(MainViewModel.ShowExtraFields)),
        new("ViewXml", "View Raw XML…", 4, "View XML…", "Show the whole ComicInfo.xml as text, and edit it", v => v.OnViewRawXml),
        new("GridView", "Grid View", 4, "Grid View", "Switch between the editor and a table view of your library", v => v.OnToggleGridView,
            Toggles: nameof(MainViewModel.IsGridViewActive)),
    };

    internal static readonly string[] ToolbarGroupTitles = { "File", "Edit", "Tools", "Archive", "View" };

    //unknown ids (e.g. a stale settings file) are skipped rather than throwing
    private void RebuildToolbar()
    {
        ToolbarPanel.Children.Clear();
        int? lastGroup = null;
        StackPanel? row = null;
        foreach (var id in _settings.Settings.ToolbarButtons)
        {
            if (Array.Find(ToolbarCatalog, d => d.Id == id) is not { } item)
                continue;

            if (lastGroup != item.Group)
            {
                if (lastGroup is not null)
                    ToolbarPanel.Children.Add(new Border { Width = 1, Margin = new Thickness(6, 2), Background = GetThemeBrush("ThSep") });
                row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
                var column = new StackPanel();
                column.Children.Add(row);
                column.Children.Add(new TextBlock
                {
                    Text = ToolbarGroupTitles[item.Group].ToUpperInvariant(),
                    FontSize = 9.5,
                    LetterSpacing = 1,
                    Opacity = 0.6,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 1, 0, 0),
                    IsHitTestVisible = false,
                });
                ToolbarPanel.Children.Add(column);
                lastGroup = item.Group;
            }
            row!.Children.Add(BuildToolbarButton(item));
        }
    }

    private Button BuildToolbarButton(ToolbarItem item)
    {
        var button = item.Toggles is null ? new Button() : new ToggleButton();
        button.Classes.Add("toolflat");
        button.Click += item.Click(this);
        if (item.Toggles is not null)
            button.Bind(ToggleButton.IsCheckedProperty, new Binding(item.Toggles) { Source = _viewModel, Mode = BindingMode.OneWay });
        if (item.ShownWhen is not null)
            button.Bind(Visual.IsVisibleProperty, new Binding(item.ShownWhen) { Source = _viewModel });

        Control? badge = item.Id switch { "Save" => BuildUnsavedDot(), "SaveAll" => BuildUnsavedCount(), _ => null };
        if (_settings.Settings.ToolbarIcons && ToolbarIcons.PathData.TryGetValue(item.Id, out var data))
            ShowAsIcon(button, item, data, badge);
        else
            ShowAsText(button, item, badge);
        return button;
    }

    private static void ShowAsText(Button button, ToolbarItem item, Control? badge)
    {
        ToolTip.SetTip(button, item.Tip);
        button.Content = item.Text;
        if (badge is null)
            return;
        badge.VerticalAlignment = VerticalAlignment.Center;
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new TextBlock { Text = item.Text });
        content.Children.Add(badge);
        button.Content = content;
    }

    //the label moves into the tooltip, and into the accessible name so screen readers still announce it;
    //a badge sits over the icon's top-right corner
    private static void ShowAsIcon(Button button, ToolbarItem item, string data, Control? badge)
    {
        var content = new Grid();
        content.Children.Add(new PathIcon { Data = Geometry.Parse(data), Width = 20, Height = 20 });
        if (badge is not null)
        {
            badge.HorizontalAlignment = HorizontalAlignment.Right;
            badge.VerticalAlignment = VerticalAlignment.Top;
            badge.Margin = badge is TextBlock ? new Thickness(0, -9, -5, 0) : new Thickness(0, -7, -11, 0);
            content.Children.Add(badge);
        }
        button.Content = content;
        button.Padding = new Thickness(8, 6);

        var tip = new StackPanel { Spacing = 2 };
        tip.Children.Add(new TextBlock { Text = item.Label, FontWeight = FontWeight.SemiBold });
        tip.Children.Add(new TextBlock { Text = item.Tip, Opacity = 0.8 });
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, item.Label);
    }

    //the same dot the file list uses, shown while the selected book(s) have edits
    private TextBlock BuildUnsavedDot()
    {
        var dot = new TextBlock { Text = "•", FontWeight = FontWeight.Bold, Foreground = GetThemeBrush("ThDirtyFg") };
        dot.Bind(Visual.IsVisibleProperty, new Binding(nameof(MainViewModel.SelectionHasUnsaved)) { Source = _viewModel });
        return dot;
    }

    private Border BuildUnsavedCount()
    {
        var badgeText = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = GetThemeBrush("ThDirtyFg"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        badgeText.Bind(TextBlock.TextProperty, new Binding(nameof(MainViewModel.DirtyCount)) { Source = _viewModel });

        var badge = new Border
        {
            Background = GetThemeBrush("ThBg2"),
            BorderBrush = GetThemeBrush("ThDirtyFg"),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(9),
            MinWidth = 18,
            Height = 18,
            Padding = new Thickness(4, 0),
            Child = badgeText,
        };
        badge.Bind(Visual.IsVisibleProperty, new Binding(nameof(MainViewModel.HasDirtyFiles)) { Source = _viewModel });
        return badge;
    }

    //the brush is a shared mutable instance ThemeService repaints in place, so a plain assignment (not a binding) stays live
    private IBrush GetThemeBrush(string key)
    {
        //not attached to a window yet during construction, so the lookup can't reach the application's
        //resources by walking up the tree - asked directly instead
        if (!this.TryFindResource(key, out var res))
            Application.Current?.TryGetResource(key, null, out res);
        return res as IBrush ?? Brushes.Gray;
    }

    private async void OnCustomizeToolbar(object? sender, RoutedEventArgs e)
    {
        var chosen = await ToolbarCustomizeDialog.ShowAsync(Owner, _settings.Settings.ToolbarButtons, ToolbarCatalog);
        if (chosen is null)
            return;
        _settings.Settings.ToolbarButtons = chosen;
        _settings.Save();
        RebuildToolbar();
    }

    private const double ToolbarScrollStep = 200;

    //always enabled rather than hidden when there's nothing to scroll - Offset just clamps
    private void OnToolbarScrollLeft(object? sender, RoutedEventArgs e)
    {
        var offset = ToolbarScroll.Offset;
        ToolbarScroll.Offset = offset.WithX(Math.Max(0, offset.X - ToolbarScrollStep));
    }

    private void OnToolbarScrollRight(object? sender, RoutedEventArgs e)
    {
        var offset = ToolbarScroll.Offset;
        var maxX = Math.Max(0, ToolbarScroll.Extent.Width - ToolbarScroll.Viewport.Width);
        ToolbarScroll.Offset = offset.WithX(Math.Min(maxX, offset.X + ToolbarScrollStep));
    }
}
