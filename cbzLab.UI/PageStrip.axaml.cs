using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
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
/// load only while the strip is shown, in one pass over the archive, and a book switched away from
/// stops loading at once: over a network share each page is a real read.
/// </summary>
public partial class PageStrip : UserControl
{
    private ArchiveService? _archive;
    private ComicFileViewModel? _file;
    private CancellationTokenSource? _loading;
    private readonly ObservableCollection<PageThumb> _pages = new();

    /// <summary>The user chose a page as the cover (its 0-based index), or null to go back to the default.</summary>
    public event Action<ComicFileViewModel, int?>? CoverChosen;

    public PageStrip()
    {
        InitializeComponent();
        PageList.ItemsSource = _pages;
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
        _loading = new CancellationTokenSource();
        _ = LoadAsync(file, _archive, _loading.Token);
    }

    /// <summary>Stops loading and frees every thumbnail; the strip is hidden or the book was closed.</summary>
    public void Clear()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        if (_file is not null)
            _file.PropertyChanged -= OnFilePropertyChanged;
        _file = null;
        foreach (var page in _pages)
        {
            page.Thumb?.Dispose();
            page.Thumb = null;
        }
        _pages.Clear();
        StatusText.Text = "";
        UpdateButtons();
    }

    private async Task LoadAsync(ComicFileViewModel file, ArchiveService archive, CancellationToken cancel)
    {
        StatusText.Text = "Reading pages…";
        var path = file.Path;
        try
        {
            var keys = await Task.Run(() => archive.ListPages(path), cancel);
            if (cancel.IsCancellationRequested)
                return;

            var byKey = new Dictionary<string, PageThumb>(StringComparer.Ordinal);
            for (var i = 0; i < keys.Count; i++)
            {
                var page = new PageThumb(i, keys[i]);
                byKey[keys[i]] = page;
                _pages.Add(page);
            }
            MarkCover();
            StatusText.Text = keys.Count == 0 ? "No pages found" : $"{keys.Count} pages";
            if (keys.Count == 0)
                return;

            await Task.Run(() => archive.ReadPages(path, (key, bytes) =>
            {
                if (!byKey.TryGetValue(key, out var page))
                    return;
                var thumb = Decode(bytes);
                Dispatcher.UIThread.Post(() =>
                {
                    //a book switched away from meanwhile: its pages are gone from the strip
                    if (cancel.IsCancellationRequested || page.Thumb is not null)
                    {
                        thumb?.Dispose();
                        return;
                    }
                    page.Thumb = thumb;
                });
            }, cancel), cancel);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!cancel.IsCancellationRequested)
                StatusText.Text = $"Couldn't read the pages: {ex.Message}";
        }
    }

    //small enough that a few hundred pages stay cheap: about 60KB each
    private static Bitmap? Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            return Bitmap.DecodeToWidth(stream, 120);
        }
        catch
        {
            return null;
        }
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
        foreach (var page in _pages)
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
