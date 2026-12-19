using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Interactivity;

namespace cbzLab.Dialogs;

//"a newer version is available": the release notes behind a twistie, then install now or later.
//with no installable asset for this platform the install button is hidden and the release page is the way on
public partial class UpdateDialog : DialogBase
{
    private string? _releaseUrl;
    private bool _install;

    public UpdateDialog()
    {
        InitializeComponent();
    }

    //true when the user chose to download and install
    public static async Task<bool> ShowAsync(
        Visual owner, string latestTag, string currentVersion, string? notes, string? releaseUrl, bool canInstall)
    {
        var dlg = new UpdateDialog { Title = "Update available", _releaseUrl = releaseUrl };
        dlg.SummaryText.Text = canInstall
            ? $"cbzLab {latestTag} is available (you have {currentVersion}). cbzLab will close and reopen once the update is ready."
            : $"cbzLab {latestTag} is available (you have {currentVersion}). There is no automatic download for this system, so get it from the release page.";
        dlg.InstallButton.IsVisible = canInstall;
        dlg.PageButton.IsVisible = !string.IsNullOrEmpty(releaseUrl);

        var text = TidyNotes(notes);
        dlg.NotesExpander.IsVisible = text.Length > 0;
        dlg.NotesText.Text = text;

        await DialogHost.ShowAsync(owner, dlg);
        return dlg._install;
    }

    //release notes are markdown; plain text is shown, so the markers that would only be noise are dropped
    internal static string TidyNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
            return "";
        var text = notes.Replace("\r\n", "\n");
        text = Regex.Replace(text, @"^#{1,6}\s*", "", RegexOptions.Multiline);
        text = Regex.Replace(text, @"\*\*(.+?)\*\*", "$1");
        text = Regex.Replace(text, @"^\s*[-*]\s+", "•  ", RegexOptions.Multiline);
        text = Regex.Replace(text, @"\[([^\]]+)\]\(([^)]+)\)", "$1 ($2)");
        return Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
    }

    private void OnInstall(object? sender, RoutedEventArgs e)
    {
        _install = true;
        Close();
    }

    private void OnLater(object? sender, RoutedEventArgs e) => Close();

    private void OnViewPage(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_releaseUrl))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(_releaseUrl) { UseShellExecute = true });
        }
        catch (Exception)
        {
            //no browser to open: the page is still in the release link, nothing more to do here
        }
    }
}
