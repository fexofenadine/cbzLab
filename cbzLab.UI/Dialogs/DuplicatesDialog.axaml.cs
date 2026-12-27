using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Dialogs;

//lists the groups found and hands back the books ticked; it never touches a file itself
public partial class DuplicatesDialog : DialogBase
{
    private readonly List<(ComicFileViewModel File, CheckBox Box)> _checks = new();
    private List<ComicFileViewModel>? _result;

    public DuplicatesDialog()
    {
        InitializeComponent();
    }

    private void Populate(IReadOnlyList<DuplicateGroup> groups)
    {
        IntroText.Text = $"{groups.Count} set{(groups.Count == 1 ? "" : "s")} of books {(groups.Count == 1 ? "looks" : "look")} like copies of each other. "
            + "All but the fullest copy are ticked. Ticked books are only selected in the list; no file is deleted.";
        foreach (var group in groups)
        {
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(new TextBlock { Text = group.Reason, FontWeight = FontWeight.SemiBold });
            foreach (var book in group.Books)
            {
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = $"{book.FileName}   {book.DetectedPageCount} pages, {book.FileSizeDisplay}", TextWrapping = TextWrapping.Wrap });
                text.Children.Add(new TextBlock { Text = book.Path, FontSize = 11, Opacity = 0.6, TextWrapping = TextWrapping.Wrap });
                var box = new CheckBox { Content = text, IsChecked = book != group.Books[0] };
                _checks.Add((book, box));
                panel.Children.Add(box);
            }
            GroupsPanel.Children.Add(panel);
        }
    }

    private void OnSelect(object? sender, RoutedEventArgs e)
    {
        _result = _checks.Where(c => c.Box.IsChecked == true).Select(c => c.File).Distinct().ToList();
        Close();
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    /// <summary>The books to select, or null if closed without choosing.</summary>
    public static async Task<List<ComicFileViewModel>?> ShowAsync(Visual owner, IReadOnlyList<DuplicateGroup> groups)
    {
        var dlg = new DuplicatesDialog();
        dlg.Populate(groups);
        await DialogHost.ShowAsync(owner, dlg);
        return dlg._result;
    }
}
