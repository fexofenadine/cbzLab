using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Dialogs;

//batch counterpart to ReviewComicVineMatchDialog: fields in ComicVineSharedTags
//that every matched file agrees on show as one ticked line; disagreement is
//flagged and left unticked. per-issue fields aren't held to that check.
public partial class ReviewComicVineBatchDialog : DialogBase
{
    //fields expected to agree across issues of the same run; divergence is flagged
    private static readonly HashSet<string> ComicVineSharedTags = new(System.StringComparer.Ordinal)
    {
        "Series", "Publisher", "Count",
        "Writer", "Penciller", "Inker", "Colorist", "Letterer", "CoverArtist", "Editor",
        "Characters", "Teams", "Locations", "StoryArc",
    };

    private readonly List<(string Tag, CheckBox Box)> _checks = new();
    private readonly SelectAllToggle _selectAll;
    private bool _applied;
    private bool _changeSeries;

    public ReviewComicVineBatchDialog()
    {
        InitializeComponent();
        _selectAll = new SelectAllToggle(SelectAllBox);
    }

    private void Populate(Dictionary<ComicFileViewModel, Dictionary<string, string>> perFileProposed, SchemaService schema,
        string matchedTo)
    {
        var allTags = perFileProposed.Values.SelectMany(d => d.Keys).Distinct().ToList();

        var groups = new List<(string Tag, List<(ComicFileViewModel File, string Value)> Changes)>();
        foreach (var tag in allTags)
        {
            var changes = perFileProposed
                .Where(kv => kv.Value.ContainsKey(tag)
                    && !string.Equals(kv.Key.GetValue(tag), kv.Value[tag], System.StringComparison.Ordinal))
                .Select(kv => (kv.Key, kv.Value[tag]))
                .ToList();
            if (changes.Count > 0)
                groups.Add((tag, changes));
        }

        //shared/structural fields first, per-issue fields after
        groups = groups.OrderBy(g => ComicVineSharedTags.Contains(g.Tag) ? 0 : 1).ToList();

        HeaderText.Text = $"Matched to {matchedTo}.\n"
            + $"ComicVine proposes changes across {perFileProposed.Count} file"
            + $"{(perFileProposed.Count == 1 ? "" : "s")}. Fields that differ across files are unticked "
            + "and flagged - review before including them.";

        foreach (var (tag, changes) in groups)
        {
            var label = schema.GetField(tag)?.Label ?? tag;
            var isShared = ComicVineSharedTags.Contains(tag);
            var distinctValues = changes.Select(c => c.Value).Distinct().ToList();

            var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var box = new CheckBox { Content = label };
            _checks.Add((tag, box));
            _selectAll.Add(box);
            headerRow.Children.Add(box);

            var row = new StackPanel { Spacing = 3 };

            if (isShared && distinctValues.Count > 1)
            {
                box.IsChecked = false;
                headerRow.Children.Add(new TextBlock
                {
                    Text = "differs across files", FontSize = 12,
                    Foreground = Brushes.OrangeRed, VerticalAlignment = VerticalAlignment.Center,
                });
                row.Children.Add(headerRow);

                foreach (var value in distinctValues)
                {
                    var count = changes.Count(c => c.Value == value);
                    row.Children.Add(new TextBlock
                    {
                        Text = $"\"{Truncate(value, 60)}\" - {count} file{(count == 1 ? "" : "s")}",
                        FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(28, 0, 0, 0),
                    });
                }
            }
            else if (isShared)
            {
                box.IsChecked = true;
                row.Children.Add(headerRow);
                row.Children.Add(new TextBlock
                {
                    Text = $"\"{Truncate(distinctValues[0], 80)}\" - all {changes.Count} file{(changes.Count == 1 ? "" : "s")}",
                    FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(28, 0, 0, 0),
                });
            }
            else
            {
                box.IsChecked = true;
                row.Children.Add(headerRow);
                row.Children.Add(new TextBlock
                {
                    Text = $"applies individually - {changes.Count} file{(changes.Count == 1 ? "" : "s")} affected",
                    FontSize = 12, Opacity = 0.7, Margin = new Thickness(28, 0, 0, 0),
                });
            }

            RowsPanel.Children.Add(row);
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private void OnApply(object? sender, RoutedEventArgs e)
    {
        _applied = true;
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        _applied = false;
        Close();
    }

    private void OnChangeSeries(object? sender, RoutedEventArgs e)
    {
        _changeSeries = true;
        Close();
    }

    //matchedTo names the series the values came from: in a batch where every book matched an issue
    //by its number, this is the first the user sees of which series was used
    public static async Task<ComicVineReview> ShowAsync(
        Visual owner, Dictionary<ComicFileViewModel, Dictionary<string, string>> perFileProposed, SchemaService schema,
        string matchedTo)
    {
        var anyChanges = perFileProposed.Values.SelectMany(d => d.Keys).Any(tag =>
            perFileProposed.Any(kv => kv.Value.TryGetValue(tag, out var v)
                && !string.Equals(kv.Key.GetValue(tag), v, System.StringComparison.Ordinal)));

        if (!anyChanges)
        {
            await MessageDialog.ShowAsync(owner, "Nothing to apply",
                $"Every matched field already matches these files (matched to {matchedTo}).");
            return new ComicVineReview(null);
        }

        var dlg = new ReviewComicVineBatchDialog();
        dlg.Populate(perFileProposed, schema, matchedTo);
        await DialogHost.ShowAsync(owner, dlg);

        if (dlg._changeSeries)
            return new ComicVineReview(null, ChangeSeries: true);
        if (!dlg._applied)
            return new ComicVineReview(null);

        return new ComicVineReview(dlg._checks.Where(c => c.Box.IsChecked == true).Select(c => c.Tag).ToList());
    }
}
