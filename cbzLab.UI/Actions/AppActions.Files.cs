using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using cbzLab.Dialogs;
using cbzLab.Models;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab;

//opening, saving, and the open files' lifecycle
public sealed partial class AppActions
{
    //asks before opening more than this many at once
    private const int LargeImportConfirmThreshold = 100;

    //below this a progress dialog is more disruptive than the wait it reports on
    private const int BulkImportProgressThreshold = 25;

    //most-recently-closed first; capped in PushRecentlyClosed, not tied to RecentFiles
    //(which tracks opens and keeps an entry even while the file is still open)
    private readonly List<string> _recentlyClosedPaths = new();
    private const int MaxRecentlyClosed = 10;

    private TopLevel? Top => TopLevel.GetTopLevel(Owner);

    //the folder a picker starts in; null leaves the picker to its own default (unset, or gone since)
    private async Task<IStorageFolder?> StartFolderAsync(TopLevel topLevel, string? path, string what)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        try
        {
            return await topLevel.StorageProvider.TryGetFolderFromPathAsync(path);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not resolve the {what}", ex);
            return null;
        }
    }

    //---------------------------------------------------------------- opening

    public async Task OpenAsync()
    {
        if (Top is not { } topLevel)
            return;

        var startLocation = await StartFolderAsync(topLevel, Settings.Settings.LastOpenFolder, "last open folder");

        IReadOnlyList<IStorageFile> picked;
        try
        {
            picked = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open comic archive",
                AllowMultiple = true,
                SuggestedStartLocation = startLocation,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Comic archives") { Patterns = new[] { "*.cbz", "*.cbr", "*.zip", "*.rar" } },
                },
            });
        }
        catch (Exception ex)
        {
            Log.Error("File picker failed", ex);
            ViewModel.StatusText = $"File picker failed: {ex.Message}";
            return;
        }

        if (picked.Count > 0)
        {
            var folder = picked[0].Path.IsFile ? System.IO.Path.GetDirectoryName(picked[0].Path.LocalPath) : null;
            if (!string.IsNullOrEmpty(folder) && folder != Settings.Settings.LastOpenFolder)
            {
                Settings.Settings.LastOpenFolder = folder;
                Settings.Save();
            }
        }

        await OpenPathsAsync(picked.Select(f => ArchiveStorage.IdOf(f.Path)).ToList());
    }

    //opens every archive in a folder, by default including subfolders. Each file keeps its own absolute
    //path, and every save path writes back to that path, so a tree imported this way saves in
    //place into its original folder without any extra bookkeeping.
    public async Task OpenFolderAsync()
    {
        if (FolderPicker is not null)
        {
            await OpenFolderWithHostAsync(false);
            return;
        }
        if (await PickFolderAsync("Open every archive in a folder") is { } root)
            await OpenPathsAndFoldersAsync(new[] { root });
    }

    //null if nothing was picked, or what was can't be read as a folder (which has been said by then)
    private async Task<string?> PickFolderAsync(string title)
    {
        if (Top is not { } topLevel)
            return null;

        var startLocation = await StartFolderAsync(topLevel, Settings.Settings.LastOpenFolder, "last open folder");

        IReadOnlyList<IStorageFolder> picked;
        try
        {
            picked = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = startLocation,
            });
        }
        catch (Exception ex)
        {
            Log.Error("Folder picker failed", ex);
            ViewModel.StatusText = $"Folder picker failed: {ex.Message}";
            return null;
        }

        if (picked.Count == 0)
            return null;

        if (ArchiveStorage.LocalPathOf(picked[0].Path) is not { } root)
        {
            await MessageDialog.ShowAsync(Owner, "Open Folder",
                $"{Uri.UnescapeDataString(picked[0].Path.ToString())} can't be read as a folder. If it's a network "
                + "share, open it in your file manager or mount it first, then try again.");
            return null;
        }
        if (root != Settings.Settings.LastOpenFolder && await Task.Run(() => System.IO.Directory.Exists(root)))
        {
            Settings.Settings.LastOpenFolder = root;
            Settings.Save();
        }
        return root;
    }

    /// <summary>Opens a mix of books and folders, as dropped on the window or given on the command line.</summary>
    public async Task OpenPathsAndFoldersAsync(IReadOnlyList<string> paths)
    {
        var folders = await Task.Run(() => paths.Where(System.IO.Directory.Exists).ToList());
        var books = paths.Except(folders).Where(ArchiveService.IsSupportedArchive).ToList();
        if (folders.Count > 0)
        {
            if (await ScanFoldersAsync(folders) is not { } found)
                return;
            books.AddRange(found);
        }
        if (books.Count == 0)
        {
            if (folders.Count == 0)
                ViewModel.StatusText = "Only cbz, cbr, zip and rar files, or folders of them, can be opened";
            return;
        }
        await OpenPathsAsync(books);
    }

    //what's in the folders, having said which couldn't be read; null if cancelled
    private async Task<(List<string> Found, List<string> Unreadable)?> ScanAsync(IReadOnlyList<string> folders)
    {
        var subfolders = Settings.Settings.OpenSubfolders;
        var progress = new ProgressDialog("Looking for comic archives", 1);
        var latest = (Found: 0, Folder: folders[0]);
        var scan = Task.Run(() => folders
            .Select(f => FolderScan.Run(f, subfolders, (count, dir) => latest = (count, dir), progress.Token)).ToList());

        //most scans are over before a dialog would be worth showing
        if (await Task.WhenAny(scan, Task.Delay(400)) != scan)
        {
            progress.ShowNonBlocking(Owner);
            while (await Task.WhenAny(scan, Task.Delay(200)) != scan)
                progress.ShowWorking($"{latest.Found} found - {latest.Folder}");
            progress.Complete();
        }

        List<FolderScan> results;
        try
        {
            results = await scan;
        }
        catch (OperationCanceledException)
        {
            ViewModel.StatusText = "Scan cancelled - nothing was opened";
            return null;
        }

        var found = results.SelectMany(r => r.Found).Distinct(PathComparison.Comparer).ToList();
        var unreadable = results.SelectMany(r => r.Unreadable).ToList();
        if (unreadable.Count > 0)
        {
            Log.Warning($"Folders that could not be read: {string.Join("; ", unreadable)}");
            await MessageDialog.ShowAsync(Owner, "Some folders could not be read",
                "Books in these were not looked for:\n\n" + string.Join("\n", unreadable.Take(15))
                + (unreadable.Count > 15 ? $"\n...and {unreadable.Count - 15} more (all are in the log)" : ""));
        }
        return (found, unreadable);
    }

    //null when there's nothing to open: none found, cancelled, or declined
    private async Task<List<string>?> ScanFoldersAsync(IReadOnlyList<string> folders)
    {
        var where = string.Join("\n", folders);
        if (await ScanAsync(folders) is not var (found, unreadable))
            return null;
        if (found.Count == 0)
        {
            if (unreadable.Count == 0)
                await MessageDialog.ShowAsync(Owner, "Open Folder", $"No cbz, cbr, zip or rar archives were found in:\n{where}"
                    + (Settings.Settings.OpenSubfolders ? "" : "\n\nSubfolders weren't searched: Include Subfolders is off in the File menu."));
            return null;
        }

        //opening a few thousand files is supported, but it is still worth being asked first
        if (found.Count >= LargeImportConfirmThreshold && !await ConfirmDialog.ShowAsync(Owner, "Open folder",
                $"Found {found.Count} archives in:\n{where}\n\nOpen all of them?", "Open All"))
        {
            ViewModel.StatusText = "Ready";
            return null;
        }
        return found;
    }

    public async Task AddLibraryFolderAsync()
    {
        if (await PickFolderAsync("Add a folder to the library") is not { } root)
            return;
        var folders = Settings.Settings.LibraryFolders;
        if (!folders.Contains(root, PathComparison.Comparer))
        {
            folders.Add(root);
            Settings.Save();
        }
        await RescanLibraryAsync(new[] { root });
    }

    public void ForgetLibraryFolder(string folder)
    {
        Settings.Settings.LibraryFolders.RemoveAll(f => PathComparison.Same(f, folder));
        Settings.Save();
        ViewModel.StatusText = $"{folder} is no longer a library folder. Its books are still open and on disk.";
    }

    /// <summary>
    /// Opens whatever is in the given library folders and not already open, and offers to drop open books
    /// from there that have gone from the disk.
    /// </summary>
    public async Task RescanLibraryAsync(IReadOnlyList<string> folders)
    {
        if (folders.Count == 0 || await ScanAsync(folders) is not var (found, unreadable))
            return;

        var open = ViewModel.OpenFiles.Select(f => f.Path).ToHashSet(PathComparison.Comparer);
        var fresh = found.Where(p => !open.Contains(p)).ToList();
        await OpenPathsAsync(fresh);
        ViewModel.StatusText = fresh.Count == 0
            ? "No new books in the library"
            : $"{fresh.Count} new book{(fresh.Count == 1 ? "" : "s")} opened from the library";

        //a folder that couldn't be read says nothing about what has gone from it
        if (unreadable.Count > 0)
            return;
        var listed = found.ToHashSet(PathComparison.Comparer);
        var unlisted = ViewModel.OpenFiles.Where(f => !f.IsDirty && !listed.Contains(f.Path)
            && folders.Any(root => PathComparison.IsWithin(root, f.Path))).ToList();
        var gone = await Task.Run(() => unlisted.Where(f => !ArchiveStorage.Current.Exists(f.Path)).ToList());
        if (gone.Count > 0 && await ConfirmDialog.ShowAsync(Owner, "Books no longer there",
                $"{gone.Count} open book{(gone.Count == 1 ? " is" : "s are")} no longer on the disk:\n\n"
                + string.Join("\n", gone.Take(15).Select(f => f.Path)) + (gone.Count > 15 ? $"\n...and {gone.Count - 15} more" : "")
                + "\n\nIf the drive is only disconnected, choose Cancel.", "Remove from List"))
            await RemoveAsync(gone);
    }

    public void ToggleOpenSubfolders()
    {
        Settings.Settings.OpenSubfolders = !Settings.Settings.OpenSubfolders;
        Settings.Save();
    }

    public async Task OpenFolderWithHostAsync(bool anyApp)
    {
        if (FolderPicker is null)
            return;
        try
        {
            ViewModel.StatusText = "Choose a folder...";
            var picked = await FolderPicker(anyApp);
            if (picked.Count == 0)
            {
                ViewModel.StatusText = "Ready";
                return;
            }
            if (picked.Count >= LargeImportConfirmThreshold &&
                !await ConfirmDialog.ShowAsync(Owner, "Open folder", $"Found {picked.Count} archives.\n\nOpen all of them?", "Open All"))
            {
                ViewModel.StatusText = "Ready";
                return;
            }
            await OpenPathsAsync(picked.ToList());
        }
        catch (Exception ex)
        {
            Log.Error("The folder picker failed", ex);
            ViewModel.StatusText = $"Could not open that folder: {ex.Message}";
        }
    }

    public async Task OpenExternalAsync()
    {
        if (ExternalOpenPicker is null)
            return;
        try
        {
            var picked = await ExternalOpenPicker();
            if (picked.Count > 0)
                await OpenPathsAsync(picked.ToList());
        }
        catch (Exception ex)
        {
            Log.Error("The other file manager's picker failed", ex);
            ViewModel.StatusText = $"Could not open from that app: {ex.Message}";
        }
    }

    //a recent entry can go stale between sessions, so it's checked at click time
    public async Task OpenRecentAsync(string path)
    {
        //off the ui thread: a share that's offline can take a while to say so
        var (exists, folderExists) = await Task.Run(() =>
        {
            var found = ArchiveStorage.Current.Exists(path);
            return (found, found || !ArchiveStorage.Current.IsFile(path) || System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(path)));
        });
        if (!exists && !folderExists)
        {
            await MessageDialog.ShowAsync(Owner, "File not reachable",
                $"The folder {ArchiveStorage.Current.Name(path)} is in can't be reached at the moment. If it's on a "
                + "network share or a removable drive, connect it and try again.");
            return;
        }
        if (!exists)
        {
            Settings.Settings.RecentFiles.Remove(path);
            Settings.Save();
            RaiseRecentFilesChanged();
            await MessageDialog.ShowAsync(Owner, "File not found",
                $"{ArchiveStorage.Current.Name(path)} no longer exists and has been removed from the recent list.");
            return;
        }
        await OpenPathsAsync(new List<string> { path });
    }

    //shared by every way of opening; already-open files are skipped, failures collected and shown together.
    //built for bulk: archives are read in parallel, the view model is updated once at the end, and
    //the recent-files list is written once instead of per file. Covers are deliberately NOT decoded
    //here - they load per visible row (see EnsureCoverAsync), which is what keeps memory flat whether
    //the user opens ten books or ten thousand.
    public async Task OpenPathsAsync(IReadOnlyList<string> paths)
    {
        //a set, not FindByPath per path: reopening a folder of thousands was a search of every open
        //book for every path given
        var alreadyOpen = ViewModel.OpenFiles.Select(f => f.Path).ToHashSet(PathComparison.Comparer);
        var pending = paths.Where(p => !alreadyOpen.Contains(p))
                           .Distinct(PathComparison.Comparer)
                           .ToList();
        if (pending.Count == 0)
            return;

        //cleared first, so a book about to be opened can't be hidden by an old filter
        if (Settings.Settings.ClearFilterOnOpen)
        {
            ViewModel.FileFilterText = "";
            ViewModel.ListFilter = ListFilter.Everything;
        }

        var progress = pending.Count >= BulkImportProgressThreshold
            ? new ProgressDialog("Opening archives", pending.Count)
            : null;
        progress?.ShowNonBlocking(Owner);

        var opened = new ComicFileViewModel?[pending.Count];
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        var unreadableXml = new System.Collections.Concurrent.ConcurrentBag<string>();
        var autoPageCount = Settings.Settings.AutoPageCount;
        var done = 0;
        var cancelled = false;

        try
        {
            await Parallel.ForEachAsync(
                Enumerable.Range(0, pending.Count),
                new ParallelOptions
                {
                    //mostly waiting on the disk or the network rather than the processor
                    MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount * 2, 8, 16),
                    //the dialog's Cancel: books already being read finish, the rest aren't started
                    CancellationToken = progress?.Token ?? default,
                },
                (index, token) =>
                {
                    var path = pending[index];
                    try
                    {
                        var result = Archive.Read(path, includeCover: false);
                        var values = ComicInfoXml.Parse(result.ComicInfoXml, out var unreadable);
                        if (unreadable)
                            unreadableXml.Add(ArchiveStorage.Current.Name(path));
                        var file = new ComicFileViewModel(path, result.Format, result.ComicInfoXml,
                            values, result.ImagePageCount);
                        //seeded into the baseline, so filling an empty Page
                        //Count on open never marks a file unsaved by itself - it's written along with
                        //the next real edit
                        if (autoPageCount && result.ImagePageCount > 0 && file.GetValue("PageCount").Length == 0)
                            file.SeedValue("PageCount", result.ImagePageCount.ToString());
                        file.RecordDiskStamp();
                        opened[index] = file;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"Failed to open '{path}'", ex);
                        failures.Add($"{ArchiveStorage.Current.Name(path)}: {ex.Message}");
                    }

                    var seen = System.Threading.Interlocked.Increment(ref done);
                    if (progress is not null)
                        Dispatcher.UIThread.Post(() => progress.Report(seen, pending.Count,
                            ArchiveStorage.Current.Name(path)));
                    return ValueTask.CompletedTask;
                });
        }
        catch (OperationCanceledException)
        {
            //whatever was read before the cancel is still opened below
            cancelled = true;
        }
        finally
        {
            progress?.Complete();
        }

        //schema extras and the view model itself are only touched here, on the ui thread, rather
        //than from the parallel loop above
        var loaded = opened.Where(f => f is not null).Select(f => f!).ToList();
        foreach (var file in loaded)
            ViewModel.RegisterExtrasFrom(file.CurrentValues.Keys);

        ViewModel.AddFiles(loaded);
        Settings.AddRecentFiles(loaded.Select(f => f.Path));
        RaiseRecentFilesChanged();

        //only when it's actually listed - a book hidden by the filter can't be selected, and
        //trying would just clear the current selection
        if (loaded.Count > 0 && Settings.Settings.AutoSelectFirstOnOpen && ViewModel.DisplayedFiles.Contains(loaded[0]))
            SelectRequested?.Invoke(loaded[0]);

        if (cancelled)
            ViewModel.StatusText = $"Opening cancelled - {loaded.Count} of {pending.Count} opened";

        if (!failures.IsEmpty)
        {
            await MessageDialog.ShowAsync(Owner, "Some files could not be opened",
                string.Join("\n", failures));
        }

        //opened with an empty form rather than refused, but the file's own metadata is unreadable
        //and a save would replace it with only what's typed here - worth knowing before editing
        if (!unreadableXml.IsEmpty)
        {
            await MessageDialog.ShowAsync(Owner, "Unreadable ComicInfo.xml",
                "The ComicInfo.xml in these files isn't valid XML, so no metadata could be read from it:\n\n"
                + string.Join("\n", unreadableXml.OrderBy(n => n))
                + "\n\nSaving one of them replaces that ComicInfo.xml with a new one holding only the fields "
                + "filled in here. Leave it unsaved if you want to repair the original by hand.");
        }
    }

    //---------------------------------------------------------------- saving

    //batch mode saves every dirty selected file (confirming formats per ConfirmBatchSave); single-file mode saves silently
    public async Task SaveAsync()
    {
        if (!ViewModel.HasSelection)
            return;

        if (ViewModel.IsBatchMode)
        {
            var targets = ViewModel.SelectedFiles.Where(f => f.IsDirty).ToList();
            if (targets.Count == 0)
            {
                ViewModel.StatusText = "No changes to save in the selection";
                return;
            }
            await SaveFilesAsync(targets, confirmFormats: Settings.Settings.ConfirmBatchSave);
        }
        else
        {
            await SaveFilesAsync(new List<ComicFileViewModel> { ViewModel.CurrentFile! }, confirmFormats: false);
        }
    }

    //Save All always confirms formats, regardless of ConfirmBatchSave (that only affects the batch-mode Save above)
    //the list as shown - filter and sort included - with the grid's columns; values as on screen, so
    //unsaved edits are in it too
    public async Task ExportCsvAsync()
    {
        var files = ViewModel.DisplayedFiles.ToList();
        if (files.Count == 0)
        {
            ViewModel.StatusText = "Nothing to export: no files in the list";
            return;
        }
        if (Top is not { } topLevel)
            return;

        var columns = Settings.Settings.GridColumns
            .Select(tag => (tag, Schema.GetField(tag)?.Label ?? tag))
            .ToList();
        try
        {
            var target = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export list as CSV",
                SuggestedFileName = "cbzLab list",
                DefaultExtension = "csv",
                FileTypeChoices = new[] { new FilePickerFileType("CSV spreadsheet") { Patterns = new[] { "*.csv" } } },
            });
            if (target is null)
                return;

            var csv = CsvExport.Build(files, columns);
            await using var stream = await target.OpenWriteAsync();
            //a BOM, so Excel reads it as UTF-8 rather than the system code page
            await using var writer = new System.IO.StreamWriter(stream, new System.Text.UTF8Encoding(true));
            await writer.WriteAsync(csv);
            ViewModel.StatusText = $"Exported {files.Count} file{(files.Count == 1 ? "" : "s")} to {target.Name}";
        }
        catch (Exception ex)
        {
            Log.Error("CSV export failed", ex);
            await MessageDialog.ShowAsync(Owner, "Export failed", ex.Message);
        }
    }

    public async Task SaveAllAsync()
    {
        var targets = ViewModel.DirtyFiles();
        if (targets.Count == 0)
        {
            ViewModel.StatusText = "Nothing to save";
            return;
        }

        await SaveFilesAsync(targets, confirmFormats: true);
    }

    //shared save pipeline: validate, optionally confirm per-file formats, progress dialog for multi-file saves
    public async Task<bool> SaveFilesAsync(List<ComicFileViewModel> files, bool confirmFormats) =>
        files.Count == 0 || await WhileNotSavingAsync(() => SaveFilesCoreAsync(files, confirmFormats));

    //one save at a time: a second ctrl+s during a slow one (a network share) would write the same book twice at once
    private readonly System.Threading.SemaphoreSlim _saveGate = new(1, 1);

    private async Task<bool> WhileNotSavingAsync(Func<Task<bool>> action)
    {
        if (!_saveGate.Wait(0))
        {
            ViewModel.StatusText = "Still saving - try again in a moment";
            return false;
        }
        try
        {
            return await action();
        }
        finally
        {
            _saveGate.Release();
        }
    }

    private async Task<bool> SaveFilesCoreAsync(List<ComicFileViewModel> files, bool confirmFormats)
    {
        var errors = files.SelectMany(f => Validation.Validate(f.FileName, f.CurrentValues)).ToList();
        if (errors.Count > 0 && !await ValidationDialog.ShowAsync(Owner, errors))
            return false;

        List<(ComicFileViewModel File, ArchiveFormat Format)> plan;
        if (confirmFormats || (files.Count > 1 && Settings.Settings.ConfirmBatchSave))
        {
            var chosen = await MultiSaveDialog.ShowAsync(Owner, files);
            if (chosen is null)
                return false;
            plan = chosen;
        }
        else
        {
            plan = files.Select(f => (f, f.Format == ArchiveFormat.Unknown ? ArchiveFormat.Cbz : f.Format)).ToList();
        }

        //cbr can't be written here, so a book that came as one is saved as a cbz copy, at a place the
        //user picks (there's no sibling to put it beside)
        var pickedDest = new Dictionary<ComicFileViewModel, string>();
        if (!ArchiveStorage.CanWriteCbr)
        {
            plan = plan.Select(p => (p.File, ArchiveFormat.Cbz)).ToList();
            foreach (var f in plan.Select(p => p.File).Where(f => f.Format == ArchiveFormat.Cbr))
            {
                var picked = await PickSaveTargetAsync(f);
                if (picked is null)
                    return false;
                pickedDest[f] = picked;
            }
        }

        if (plan.Any(p => p.Format == ArchiveFormat.Cbr) && Archive.FindRarTool() is null)
        {
            await MessageDialog.ShowAsync(Owner, "No RAR tool available",
                "Saving as CBR requires an external RAR tool. Set its path in Settings, "
                + "or choose CBZ as the output format instead.");
            return false;
        }

        var targets = plan
            .Select(p => (p.File, p.Format, Dest: pickedDest.TryGetValue(p.File, out var chosenDest) ? chosenDest : SavePlanner.DestinationFor(p.File.Path, p.File.Format, p.Format)))
            .ToList();

        //a conversion onto another book that's open here would leave that open copy describing a
        //file that no longer exists - refused rather than asked about
        var openClash = targets
            .Where(t => SavePlanner.IsConversion(t.File.Path, t.Dest)
                        && ViewModel.FindByPath(t.Dest) is { } other && !ReferenceEquals(other, t.File))
            .Select(t => ArchiveStorage.Current.Name(t.Dest))
            .ToList();
        if (openClash.Count > 0)
        {
            await MessageDialog.ShowAsync(Owner, "Can't convert",
                "Converting would overwrite these files, which are also open here:\n\n"
                + string.Join("\n", openClash) + "\n\nClose them first, or keep the current format.");
            return false;
        }

        var clashes = SavePlanner.Clashes(targets.Select(t => (t.File.Path, t.Dest)).ToList(), ArchiveStorage.Current.Exists);
        if (clashes.Count > 0 && !await ConfirmDialog.ShowAsync(Owner, "Replace existing files?",
                "Converting to the new format writes a new file beside each original, and these already exist:\n\n"
                + string.Join("\n", clashes.Select(ArchiveStorage.Current.Name))
                + "\n\nReplace them? Nothing is saved if you cancel.", "Replace"))
            return false;

        //saved in place over a file something else has changed since it was read here: say so first
        var changedOnDisk = await Task.Run(() => targets
            .Where(t => !SavePlanner.IsConversion(t.File.Path, t.Dest) && t.File.ChangedOnDisk())
            .Select(t => t.File.FileName)
            .ToList());
        if (changedOnDisk.Count > 0 && !await ConfirmDialog.ShowAsync(Owner, "Changed on disk",
                (changedOnDisk.Count == 1 ? "This file was" : "These files were")
                + " changed by another program since cbzLab opened them:\n\n"
                + string.Join("\n", changedOnDisk)
                + "\n\nSaving replaces their metadata with what's shown here, so anything the other program wrote "
                + "to it is lost (their pages are kept either way). To see their version instead, cancel and use "
                + "Revert.", "Save Anyway"))
            return false;

        ProgressDialog? progress = plan.Count > 1 ? new ProgressDialog("Saving files", plan.Count) : null;
        progress?.ShowNonBlocking(Owner);

        var failures = new List<string>();
        var saved = 0;
        var converted = 0;
        var i = 0;
        foreach (var (file, format, dest) in targets)
        {
            if (progress?.IsCancelled == true)
                break;
            i++;
            progress?.Report(i, plan.Count, file.FileName);

            var sourcePath = file.Path;
            try
            {
                var written = file.BuildWriteValues();
                var xml = ComicInfoXml.Build(file.RawXml, written);
                await Task.Run(() => Archive.Save(sourcePath, dest, format, xml));
                file.MarkSaved(xml, dest, format, written);
                DropDraft(file, sourcePath);
                saved++;
                if (SavePlanner.IsConversion(sourcePath, dest))
                    converted++;
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to save '{file.Path}' as {format}", ex);
                failures.Add($"{file.FileName}: {ex.Message}");
            }
        }

        progress?.Complete();
        ViewModel.RefreshEditor();

        if (failures.Count > 0)
        {
            await MessageDialog.ShowAsync(Owner, "Some files could not be saved", string.Join("\n\n", failures));
            return false;
        }
        if (saved < targets.Count)
        {
            //false, so a close that asked for this save doesn't go ahead without the rest
            ViewModel.StatusText = $"Save cancelled - {saved} of {targets.Count} files saved";
            return false;
        }

        ViewModel.StatusText = (saved == 1 ? "Saved 1 file" : $"Saved {saved} files")
            + (converted == 0 ? "" : $" - {converted} converted to a new file, original kept");
        return true;
    }

    //asks where to save a book, offering cbr only where it can be written; null if cancelled
    private async Task<string?> PickSaveTargetAsync(ComicFileViewModel file)
    {
        if (Top is not { } topLevel)
            return null;

        var cbzType = new FilePickerFileType("Comic ZIP archive") { Patterns = new[] { "*.cbz" } };
        var cbrType = new FilePickerFileType("Comic RAR archive") { Patterns = new[] { "*.cbr" } };
        var defaultIsCbr = Settings.Settings.DefaultSaveFormat.Equals("cbr", StringComparison.OrdinalIgnoreCase);
        var types = !ArchiveStorage.CanWriteCbr ? new[] { cbzType }
            : defaultIsCbr ? new[] { cbrType, cbzType } : new[] { cbzType, cbrType };

        try
        {
            var target = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save comic archive as",
                SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(ArchiveStorage.Current.Name(file.Path)),
                DefaultExtension = ArchiveStorage.CanWriteCbr ? null : "cbz",
                FileTypeChoices = types,
            });
            return target is null ? null : ArchiveStorage.IdOf(target.Path);
        }
        catch (Exception ex)
        {
            Log.Error("Save As picker failed", ex);
            ViewModel.StatusText = $"Save As failed: {ex.Message}";
            return null;
        }
    }

    //single file only - doesn't apply to a batch selection
    public Task SaveAsAsync() => WhileNotSavingAsync(SaveAsCoreAsync);

    private async Task<bool> SaveAsCoreAsync()
    {
        var file = ViewModel.CurrentFile;
        if (file is null || ViewModel.IsBatchMode)
        {
            ViewModel.StatusText = "Save As works on a single selected file";
            return false;
        }

        var path = await PickSaveTargetAsync(file);
        if (path is null)
            return false;
        var format = !ArchiveStorage.CanWriteCbr || !path.EndsWith(".cbr", StringComparison.OrdinalIgnoreCase)
            ? ArchiveFormat.Cbz
            : ArchiveFormat.Cbr;

        //the picker already confirms replacing a file on disk, but not one that's open here
        if (ViewModel.FindByPath(path) is { } openElsewhere && !ReferenceEquals(openElsewhere, file))
        {
            await MessageDialog.ShowAsync(Owner, "Can't save there",
                $"{ArchiveStorage.Current.Name(path)} is also open here. Close it first, or choose another name.");
            return false;
        }

        if (format == ArchiveFormat.Cbr && Archive.FindRarTool() is null)
        {
            await MessageDialog.ShowAsync(Owner, "No RAR tool available",
                "Saving as CBR requires an external RAR tool. Set its path in Settings, or save as CBZ instead.");
            return false;
        }

        var errors = Validation.Validate(file.FileName, file.CurrentValues);
        if (errors.Count > 0 && !await ValidationDialog.ShowAsync(Owner, errors))
            return false;

        try
        {
            var sourcePath = file.Path;
            var written = file.BuildWriteValues();
            var xml = ComicInfoXml.Build(file.RawXml, written);
            await Task.Run(() => Archive.Save(sourcePath, path, format, xml));
            file.MarkSaved(xml, path, format, written);
            DropDraft(file, sourcePath);
            Settings.AddRecentFile(path);
            RaiseRecentFilesChanged();
            ViewModel.RefreshEditor();
            ViewModel.StatusText = $"Saved as {ArchiveStorage.Current.Name(path)}";
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Save As failed for '{file.Path}' -> '{path}'", ex);
            await MessageDialog.ShowAsync(Owner, "Save failed", ex.Message);
            return false;
        }
    }

    //forgetting the version too, so an edit made while the save ran gets a new draft at the next tick
    private void DropDraft(ComicFileViewModel file, string path)
    {
        _autosave.Clear(path);
        _autosavedVersion.Remove(file);
    }

    //---------------------------------------------------------------- file lifecycle (revert/remove/close)

    public async Task RevertAsync()
    {
        var file = ViewModel.CurrentFile;
        if (file is null)
            return;
        if (file.IsDirty && !await ConfirmDialog.ShowAsync(Owner, "Revert file",
                $"Discard all edits on {file.FileName} and reload it from disk?", "Revert"))
            return;

        try
        {
            var result = await Task.Run(() => Archive.Read(file.Path));
            var values = ComicInfoXml.Parse(result.ComicInfoXml);
            ViewModel.RegisterExtrasFrom(values.Keys);
            file.ReloadFrom(result.ComicInfoXml, values, result.ImagePageCount);
            await file.LoadCoverAsync(result.CoverBytes);
            ViewModel.RefreshEditor();
            ViewModel.StatusText = $"Reverted {file.FileName}";
        }
        catch (Exception ex)
        {
            Log.Error($"Revert failed for '{file.Path}'", ex);
            await MessageDialog.ShowAsync(Owner, "Revert failed", ex.Message);
        }
    }

    //shared by Remove, Close and Close All - confirms first if any target has unsaved changes.
    //false if the user cancelled
    public async Task<bool> RemoveAsync(IReadOnlyList<ComicFileViewModel> files)
    {
        if (files.Count == 0)
            return false;
        var dirty = files.Where(f => f.IsDirty).Select(f => f.FileName).ToList();
        if (dirty.Count > 0)
        {
            var ok = await ConfirmDialog.ShowAsync(Owner, "Unsaved changes",
                "These files have unsaved changes that will be lost:\n\n" + string.Join("\n", dirty),
                "Remove Anyway");
            if (!ok)
                return false;
        }
        foreach (var file in files)
        {
            PushRecentlyClosed(file.Path);
            _autosave.Clear(file.Path);
        }
        ViewModel.RemoveFiles(files.ToList());
        return true;
    }

    public bool HasRecentlyClosed => _recentlyClosedPaths.Count > 0;

    private void PushRecentlyClosed(string path)
    {
        _recentlyClosedPaths.RemoveAll(p => PathComparison.Same(p, path));
        _recentlyClosedPaths.Insert(0, path);
        if (_recentlyClosedPaths.Count > MaxRecentlyClosed)
            _recentlyClosedPaths.RemoveRange(MaxRecentlyClosed, _recentlyClosedPaths.Count - MaxRecentlyClosed);
    }

    public async Task ReopenLastClosedAsync()
    {
        while (_recentlyClosedPaths.Count > 0)
        {
            var path = _recentlyClosedPaths[0];
            _recentlyClosedPaths.RemoveAt(0);
            if (!await Task.Run(() => ArchiveStorage.Current.Exists(path)))
                continue;
            await OpenPathsAsync(new List<string> { path });
            return;
        }
        ViewModel.StatusText = "No recently closed file to reopen.";
    }
}
