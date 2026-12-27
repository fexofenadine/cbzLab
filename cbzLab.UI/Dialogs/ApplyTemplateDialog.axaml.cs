using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using cbzLab.Services;

namespace cbzLab.Dialogs;

public partial class ApplyTemplateDialog : DialogBase
{
    private TemplateService? _templates;
    private SchemaService? _schema;
    private bool _apply;

    public ApplyTemplateDialog()
    {
        InitializeComponent();
    }

    private string? Chosen => TemplateCombo.SelectedItem as string;

    private void Fill()
    {
        TemplateCombo.ItemsSource = _templates!.Names;
        TemplateCombo.SelectedIndex = 0;
    }

    private void OnTemplateChanged(object? sender, SelectionChangedEventArgs e) =>
        PreviewText.Text = Chosen is not { } name ? "" : string.Join("\n",
            _templates!.Get(name).Select(v => $"{_schema!.GetField(v.Key)?.Label ?? v.Key}: {v.Value}"));

    private async void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (Chosen is not { } name || !await ConfirmDialog.ShowAsync(this, "Delete template",
                $"Delete the template '{name}'? Books it was used on keep their values.", "Delete"))
            return;
        _templates!.Delete(name);
        if (_templates.Names.Count == 0)
            Close();
        else
            Fill();
    }

    private void OnApply(object? sender, RoutedEventArgs e)
    {
        _apply = Chosen is not null;
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    public static async Task<(string Name, bool OnlyEmpty)?> ShowAsync(Visual owner, TemplateService templates, SchemaService schema)
    {
        var dlg = new ApplyTemplateDialog { _templates = templates, _schema = schema };
        dlg.Fill();
        await DialogHost.ShowAsync(owner, dlg);
        return dlg._apply ? (dlg.Chosen!, dlg.OnlyEmptyCheck.IsChecked == true) : null;
    }
}
