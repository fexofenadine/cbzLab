using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Dialogs;

//asks where to start numbering, showing every book's number before anything changes
public partial class NumberSequenceDialog : DialogBase
{
    private IReadOnlyList<ComicFileViewModel> _files = Array.Empty<ComicFileViewModel>();
    private int? _result;

    public NumberSequenceDialog()
    {
        InitializeComponent();
    }

    private int First => (int)(FirstBox.Value ?? 1);

    private void OnFirstChanged(object? sender, NumericUpDownValueChangedEventArgs e) =>
        PreviewText.Text = string.Join("\n", SequenceNumbering.Plan(_files, First).Select(p => $"#{p.Number}   {p.File.FileName}"));

    private void OnApply(object? sender, RoutedEventArgs e)
    {
        _result = First;
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    /// <summary>The first number to use, or null if cancelled.</summary>
    public static async Task<int?> ShowAsync(Visual owner, IReadOnlyList<ComicFileViewModel> files)
    {
        var dlg = new NumberSequenceDialog { Title = "Number in Sequence", _files = files };
        //carries on from the first book's own number, if it has a plain one
        var existing = SequenceNumbering.Plan(files, 1)[0].File.GetValue("Number");
        dlg.FirstBox.Value = int.TryParse(existing, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= 99999 ? n : 1;
        await DialogHost.ShowAsync(owner, dlg);
        return dlg._result;
    }
}
