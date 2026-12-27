using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using cbzLab.Services;

namespace cbzLab;

/// <summary>
/// Fills a list with a book's pages, reading each thumbnail only as it scrolls into view (a rar, which
/// can't be read out of order, loads in one pass): over a network share each page is a real read.
/// </summary>
public sealed class PageThumbLoader
{
    private readonly TextBlock _status;
    private string _path = "";
    private ArchiveService? _archive;
    private CancellationTokenSource? _loading;

    //every page in the book, so one taken out of Pages is still freed, or put back
    private List<PageThumb> _all = new();

    //pages on screen whose thumbnails haven't been read yet, by key. the reading thread takes from it
    //while scrolling adds and removes, so it's locked
    private readonly Dictionary<string, PageThumb> _wanted = new(StringComparer.Ordinal);
    private bool _reading;

    public PageThumbLoader(ListBox list, TextBlock status)
    {
        _status = status;
        list.ItemsSource = Pages;
        list.ContainerPrepared += (_, e) => Want(e.Index);
        list.ContainerClearing += (_, e) =>
        {
            if (e.Container.DataContext is PageThumb page)
                lock (_wanted)
                    _wanted.Remove(page.Key);
        };
    }

    /// <summary>What the list shows, in its order.</summary>
    public ObservableCollection<PageThumb> Pages { get; } = new();

    /// <summary>The whole book, in reading order.</summary>
    public IReadOnlyList<PageThumb> All => _all;

    private void Want(int index)
    {
        if (index < 0 || index >= Pages.Count || Pages[index].WasRead)
            return;
        lock (_wanted)
            _wanted[Pages[index].Key] = Pages[index];
        if (!_reading && _archive is not null && _loading is not null)
            _ = ReadWantedAsync(_path, _archive, _loading.Token);
    }

    //the earliest page still wanted
    private string? NextWanted()
    {
        lock (_wanted)
            return _wanted.Values.MinBy(p => p.Index)?.Key;
    }

    /// <summary>Stops loading and frees every thumbnail.</summary>
    public void Clear()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        _reading = false;
        lock (_wanted)
            _wanted.Clear();
        foreach (var page in _all)
        {
            page.Thumb?.Dispose();
            page.Thumb = null;
        }
        _all = new List<PageThumb>();
        Pages.Clear();
        _status.Text = "";
    }

    /// <summary>Replaces what's shown with the pages of the book at <paramref name="path"/>; false if it couldn't, or was cleared meanwhile.</summary>
    public async Task<bool> LoadAsync(string path, ArchiveService archive)
    {
        Clear();
        _path = path;
        _archive = archive;
        _loading = new CancellationTokenSource();
        var cancel = _loading.Token;
        _status.Text = "Reading pages…";
        try
        {
            var keys = await Task.Run(() => archive.ListPages(path), cancel);
            if (cancel.IsCancellationRequested)
                return false;

            //adding them puts the first few on screen, which is what starts them being read
            _all = keys.Select((key, i) => new PageThumb(i, key)).ToList();
            foreach (var page in _all)
                Pages.Add(page);
            _status.Text = keys.Count == 0 ? "No pages found" : $"{keys.Count} pages";
            return true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!cancel.IsCancellationRequested)
                _status.Text = $"Couldn't read the pages: {ex.Message}";
        }
        return false;
    }

    private async Task ReadWantedAsync(string path, ArchiveService archive, CancellationToken cancel)
    {
        _reading = true;
        //let the rest of what just came on screen be asked for first
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (cancel.IsCancellationRequested)
            return;

        //the archive is only held open while there are pages to read, so a save isn't kept waiting
        var byKey = _all.ToDictionary(p => p.Key, StringComparer.Ordinal);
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
                _status.Text = $"Couldn't read the pages: {ex.Message}";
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
}
