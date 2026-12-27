using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab;

/// <summary>One page in the strip: its place in the book, its thumbnail once decoded, whether it's the chosen cover.</summary>
public class PageThumb : ViewModelBase
{
    public PageThumb(int index, string key)
    {
        Index = index;
        Key = key;
    }

    //0-based, as ComicInfo's Page Image counts
    public int Index { get; }
    public string Key { get; }

    public string Caption => IsCover ? $"{Index + 1} · Cover" : (Index + 1).ToString(CultureInfo.CurrentCulture);

    public Bitmap? Thumb
    {
        get => _thumb;
        set => SetProperty(ref _thumb, value);
    }
    private Bitmap? _thumb;

    //asked for once: a page that won't decode isn't read again each time it scrolls past
    public bool WasRead { get; set; }

    public bool IsCover
    {
        get => _isCover;
        set
        {
            if (SetProperty(ref _isCover, value))
                OnPropertyChanged(nameof(Caption));
        }
    }
    private bool _isCover;
}

/// <summary>
/// The open book's pages as thumbnails, read-only, for checking them and choosing the cover. Pages
/// load only while the strip is shown, and a book switched away from stops loading at once.
/// </summary>
public partial class PageStrip : UserControl
{
    private ArchiveService? _archive;
    private ComicFileViewModel? _file;
    private readonly PageThumbLoader _pages;

    /// <summary>The user chose a page as the cover (its 0-based index), or null to go back to the default.</summary>
    public event Action<ComicFileViewModel, int?>? CoverChosen;

    public PageStrip()
    {
        InitializeComponent();
        _pages = new PageThumbLoader(PageList, StatusText);
    }

    public void Attach(ArchiveService archive) => _archive = archive;

    /// <summary>Shows <paramref name="file"/>'s pages, or clears the strip for null. The same book again is a no-op.</summary>
    public void Show(ComicFileViewModel? file)
    {
        if (ReferenceEquals(file, _file))
            return;

        Clear();
        _file = file;
        if (file is null || _archive is null)
            return;

        file.PropertyChanged += OnFilePropertyChanged;
        _ = LoadAsync(file, _archive);
    }

    private async Task LoadAsync(ComicFileViewModel file, ArchiveService archive)
    {
        if (await _pages.LoadAsync(file.Path, archive))
            MarkCover();
    }

    /// <summary>Stops loading and frees every thumbnail; the strip is hidden or the book was closed.</summary>
    public void Clear()
    {
        if (_file is not null)
            _file.PropertyChanged -= OnFilePropertyChanged;
        _file = null;
        _pages.Clear();
        UpdateButtons();
    }

    private void OnFilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ComicFileViewModel.CoverChoice))
            MarkCover();
    }

    private int? ChosenCover =>
        _file is not null && int.TryParse(_file.CoverChoice, NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : null;

    private void MarkCover()
    {
        var chosen = ChosenCover;
        foreach (var page in _pages.Pages)
            page.IsCover = page.Index == chosen;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var selected = PageList.SelectedItem as PageThumb;
        SetCoverButton.IsEnabled = selected is not null && !selected.IsCover;
        ClearCoverButton.IsEnabled = ChosenCover is not null;
    }

    private void OnPageSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void OnSetCover(object? sender, RoutedEventArgs e)
    {
        if (_file is not null && PageList.SelectedItem is PageThumb page && !page.IsCover)
            CoverChosen?.Invoke(_file, page.Index);
    }

    private void OnPageDoubleTapped(object? sender, TappedEventArgs e) => OnSetCover(sender, e);

    private void OnClearCover(object? sender, RoutedEventArgs e)
    {
        if (_file is not null && ChosenCover is not null)
            CoverChosen?.Invoke(_file, null);
    }
}
