using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Interactivity;
using cbzLab.Services;

namespace cbzLab.Dialogs;

//the whole ComicInfo.xml as editable text. Apply reads it back like a paste would, replacing the book's
//metadata as one unsaved, undoable edit; text that isn't ComicInfo XML is refused and the dialog stays open
public partial class RawXmlDialog : DialogBase
{
    private Dictionary<string, string>? _result;
    private byte[]? _raw;

    public RawXmlDialog()
    {
        InitializeComponent();
    }

    //the values to apply, or null if the user cancelled or changed nothing
    public static async Task<Dictionary<string, string>?> ShowAsync(Visual owner, string fileName, byte[]? raw, string xml)
    {
        var dlg = new RawXmlDialog { Title = "ComicInfo.xml", _raw = raw };
        dlg.HintText.Text = $"{fileName} - includes edits not yet saved. Changes made here replace the book's metadata when you apply them.";
        dlg.XmlBox.Text = xml;
        await DialogHost.ShowAsync(owner, dlg);
        return dlg._result;
    }

    private void OnApply(object? sender, RoutedEventArgs e)
    {
        var values = ComicInfoXml.FromEdited(_raw, XmlBox.Text ?? "", out var problem);
        if (values is null)
        {
            ErrorText.Text = problem;
            return;
        }
        _result = values;
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
