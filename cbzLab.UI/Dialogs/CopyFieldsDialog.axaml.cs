using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Dialogs;

//Number/PageCount start unchecked - copying them by default across a batch
//of different issues would be a predictable footgun
public partial class CopyFieldsDialog : DialogBase
{
    private static readonly HashSet<string> PerFileDefaultOff = new() { "Number", "PageCount" };

    //what belongs to one issue rather than a whole run of them
    private static readonly HashSet<string> TemplateDefaultOff = new()
        { "Number", "PageCount", "Title", "Summary", "Year", "Month", "Day", "Web", "AlternateNumber", "Notes" };

    private readonly List<(string Tag, CheckBox Box)> _checks = new();
    private List<string>? _result;

    public CopyFieldsDialog()
    {
        InitializeComponent();
    }

    private void Populate(ComicFileViewModel source, SchemaService schema, HashSet<string> defaultOff)
    {
        foreach (var field in schema.Fields)
        {
            var value = source.GetValue(field.Tag);
            if (value.Length == 0)
                continue;

            var box = new CheckBox
            {
                Content = $"{field.Label}: {Truncate(value, 40)}",
                IsChecked = !defaultOff.Contains(field.Tag),
            };
            _checks.Add((field.Tag, box));
            ChecksPanel.Children.Add(box);
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private void OnNameChanged(object? sender, TextChangedEventArgs e) => CopyButton.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);

    private void OnCopy(object? sender, RoutedEventArgs e)
    {
        _result = _checks.Where(c => c.Box.IsChecked == true).Select(c => c.Tag).ToList();
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        _result = null;
        Close();
    }

    //returns chosen tags, or null if cancelled or the source has nothing to offer
    public static async Task<List<string>?> ShowAsync(
        Visual owner, ComicFileViewModel source, int targetCount, SchemaService schema)
    {
        if (schema.Fields.All(f => source.GetValue(f.Tag).Length == 0))
        {
            await MessageDialog.ShowAsync(owner, "Copy fields", $"'{source.FileName}' has no populated fields to copy.");
            return null;
        }

        var dlg = new CopyFieldsDialog();
        dlg.IntroText.Text = $"Copy from '{source.FileName}' to the other "
            + $"{targetCount} selected file{(targetCount == 1 ? "" : "s")}:";
        dlg.Populate(source, schema, PerFileDefaultOff);
        await DialogHost.ShowAsync(owner, dlg);
        return dlg._result;
    }

    /// <summary>The same choice of fields, plus a name to keep their values under; null if cancelled.</summary>
    public static async Task<(string Name, List<string> Tags)?> ShowForTemplateAsync(
        Visual owner, ComicFileViewModel source, SchemaService schema)
    {
        var dlg = new CopyFieldsDialog { Title = "Save as Template" };
        dlg.IntroText.Text = $"Keep these values from '{source.FileName}' to use on other books:";
        dlg.NoteText.Text = "Fields that usually differ from issue to issue start unchecked.";
        dlg.NameBox.IsVisible = true;
        dlg.CopyButton.Content = "Save";
        dlg.CopyButton.IsEnabled = false;
        dlg.Populate(source, schema, TemplateDefaultOff);
        await DialogHost.ShowAsync(owner, dlg);
        return dlg._result is { Count: > 0 } tags ? (dlg.NameBox.Text!.Trim(), tags) : null;
    }
}
