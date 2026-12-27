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
/// load only while the strip is shown and only as they scroll into view (a rar, which can't be read out
/// of order, loads in one pass), and a book switched away from stops loading at once: over a network
/// share each page is a real read.
/// </summary>
public partial class PageStrip : UserControl
{
    private ArchiveService? _archive;
    private ComicFileViewModel? _file;
    private CancellationTokenSource? _loading;
    private readonly ObservableCollection<PageThumb> _pages = new();

    //pages on screen whose thumbnails haven't been read yet, by key. the reading thread takes from it
    //while scrolling adds and removes, so it's locked
    private readonly Dictionary<string, PageThumb> _wanted = new(StringComparer.Ordinal);
    private bool _reading;

    /// <summary>The user chose a page as the cover (its 0-based index), or null to go back to the default.</summary>
    public event Action<ComicFileViewModel, int?>? CoverChosen;

    public PageStrip()
    {
        InitializeComponent();
        PageList.ItemsSource = _pages;
        PageList.ContainerPrepared += (_, e) => Want(e.Index);
        PageList.ContainerClearing += (_, e) =>
        {
            if (e.Container.DataContext is PageThumb page)
                lock (_wanted)
                    _wanted.Remove(page.Key);
        };
    }

    private void Want(int index)
    {
        if (index < 0 || index >= _pages.Count || _pages[index].WasRead)
            return;
        lock (_wanted)
            _wanted[_pages[index].Key] = _pages[index];
        if (!_reading && _file is not null && _archive is not null && _loading is not null)
            _ = ReadWantedAsync(_file.Path, _archive, _loading.Token);
    }

    //the leftmost page still wanted
    private string? NextWanted()
    {
        lock (_wanted)
            return _wanted.Values.MinBy(p => p.Index)?.Key;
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
        _reading = false;
        lock (_wanted)
            _wanted.Clear();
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

            //adding them puts the first few on screen, which is what starts them being read
            for (var i = 0; i < keys.Count; i++)
                _pages.Add(new PageThumb(i, keys[i]));
            MarkCover();
            StatusText.Text = keys.Count == 0 ? "No pages found" : $"{keys.Count} pages";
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

    private async Task ReadWantedAsync(string path, ArchiveService archive, CancellationToken cancel)
    {
        _reading = true;
        //let the rest of what just came on screen be asked for first
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (cancel.IsCancellationRequested)
            return;

        //the archive is only held open while there are pages to read, so a save isn't kept waiting
        var byKey = _pages.ToDictionary(p => p.Key, StringComparer.Ordinal);
        try
        {
            while (NextWanted() is not null)
            {
                await Task.Run(() => archive.ReadPages(path, NextWanted, (key, bytes) =>
                {
                    lock (_wanted)
                        _wanted.Remove(key);
                    if (!byKey.TryGetValue(key, out var page) || page.WasRead)
                        return;
                    page.WasRead = true;
                    var thumb = Decode(bytes);
                    Dispatcher.UIThread.Post(() =>
                    {
                        //a book switched away from meanwhile: its pages are gone from the strip
                        if (cancel.IsCancellationRequested)
                            thumb?.Dispose();
                        else
                            page.Thumb = thumb;
                    });
                }, cancel), cancel);
                //anything the archive didn't hand over isn't going to come by asking again
                lock (_wanted)
                    foreach (var key in _wanted.Where(w => w.Value.WasRead).Select(w => w.Key).ToList())
                        _wanted.Remove(key);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!cancel.IsCancellationRequested)
            {
                StatusText.Text = $"Couldn't read the pages: {ex.Message}";
                lock (_wanted)
                    _wanted.Clear();
            }
        }
        finally
        {
            //a newer book has its own reader, and its own say over this
            if (!cancel.IsCancellationRequested)
                _reading = false;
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
