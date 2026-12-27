using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using cbzLab.Dialogs;
using cbzLab.Models;
using Avalonia.Media.Imaging;
using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab;

//the Tools, View and Help menus' actions, Combine and Trim
public sealed partial class AppActions
{
    //---------------------------------------------------------------- metadata tools

    //never overwrites a field that already has a value
    public void GuessFromFilename()
    {
        if (!ViewModel.HasSelection)
            return;

        var filled = 0;
        using (ViewModel.History.Begin("Guess from Filename"))
        using (ViewModel.DeferRefresh())
        {
            foreach (var file in ViewModel.SelectedFiles)
                filled += ApplyGuess(file, FilenameGuessService.FromPath(file.Path));
        }

        ViewModel.RefreshEditor();
        ViewModel.StatusText = filled == 0
            ? "No new values guessed from filename"
            : $"Filled {filled} field{(filled == 1 ? "" : "s")} from filename";
    }

    private static int ApplyGuess(ComicFileViewModel file, FilenameGuessService.Guess guess)
    {
        var filled = 0;
        void TryApply(string tag, string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || file.GetValue(tag).Length > 0)
                return;
            file.SetValue(tag, value);
            filled++;
        }

        TryApply("Series", guess.Series);
        TryApply("Number", guess.Number);
        TryApply("Volume", guess.Volume);
        TryApply("Year", guess.Year);
        TryApply("Count", guess.Count);
        return filled;
    }

    //counts the pages of every selected book and writes the count to its Page Count field
    public async Task AutoPageCountAsync()
    {
        var files = ViewModel.SelectedFiles.ToList();
        if (files.Count == 0)
            return;

        //a book opened without its pages counted (none found then, or not looked for) is read now
        var uncounted = files.Where(f => f.DetectedPageCount == 0).Select(f => (File: f, f.Path)).ToList();
        var failures = new List<string>();
        if (uncounted.Count > 0)
        {
            ViewModel.StatusText = uncounted.Count == 1 ? "Counting pages…" : $"Counting pages in {uncounted.Count} books…";
            var counted = await Task.Run(() => uncounted.Select(u =>
            {
                try
                {
                    return (u.File, Count: Archive.Read(u.Path, includeCover: false).ImagePageCount, Error: (string?)null);
                }
                catch (Exception ex)
                {
                    Log.Error($"Auto page count failed for '{u.Path}'", ex);
                    return (u.File, Count: 0, Error: (string?)ex.Message);
                }
            }).ToList());
            foreach (var (file, count, error) in counted)
            {
                if (error is null)
                    file.DetectedPageCount = count;
                else
                    failures.Add($"{file.FileName}: {error}");
            }
        }

        var failed = failures.Count;
        var done = files.Where(f => f.DetectedPageCount > 0).ToList();
        using (ViewModel.History.Begin("Auto Page Count"))
        using (ViewModel.DeferRefresh())
        {
            foreach (var file in done)
                file.SetValue("PageCount", file.DetectedPageCount.ToString());
        }
        ViewModel.RefreshEditor();

        ViewModel.StatusText = files.Count == 1 && done.Count == 1
            ? $"Page count set to {done[0].DetectedPageCount}"
            : $"Page count set on {done.Count} of {files.Count} books";
        if (failed > 0)
            await MessageDialog.ShowAsync(Owner, "Page count failed", string.Join("\n", failures));
    }

    //from the page strip: page is 0-based, null goes back to the default first/last page. an edit like
    //any other, so it can be undone and isn't written until the book is saved
    public void SetCover(ComicFileViewModel file, int? page)
    {
        using (ViewModel.History.Begin(page is null ? "Use Default Cover" : "Set Cover"))
            file.SetValue(ComicInfoXml.FrontCoverTag, page?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "");
        ViewModel.StatusText = page is null
            ? $"{file.FileName}: cover back to the default page"
            : $"{file.FileName}: page {page + 1} set as the cover";
    }

    //scoped to the selection, or every open file when nothing is selected - same rule as
    //Find and Replace, so the two tools behave consistently
    private bool _openingCover;

    /// <summary>The cover at its full resolution, read from the book: the list only holds a thumbnail.</summary>
    public async Task ShowCoverAsync(ComicFileViewModel? file)
    {
        if (file is null || _openingCover)
            return;
        _openingCover = true;
        try
        {
            ViewModel.StatusText = "Reading the cover…";
            var (path, choice) = (file.Path, file.CoverChoice);
            using var cover = await Task.Run(() =>
                Archive.ReadCoverBytes(path, choice) is { } bytes ? new Bitmap(new MemoryStream(bytes)) : null);
            ViewModel.UpdateStatus();
            if (cover is null)
                ViewModel.StatusText = $"No cover could be read from {file.FileName}";
            else
                await CoverDialog.ShowAsync(Owner, file.FileName, cover);
        }
        catch (Exception ex)
        {
            Log.Warning($"Could not show the cover of '{file.Path}': {ex.Message}");
            ViewModel.StatusText = $"The cover of {file.FileName} couldn't be shown: {ex.Message}";
        }
        finally
        {
            _openingCover = false;
        }
    }

    public async Task NumberInSequenceAsync()
    {
        var files = ViewModel.SelectedFiles.ToList();
        if (files.Count == 0)
        {
            ViewModel.StatusText = "Select the books to number first";
            return;
        }
        if (await NumberSequenceDialog.ShowAsync(Owner, files) is not { } first)
            return;

        using (ViewModel.History.Begin("Number in Sequence"))
        using (ViewModel.DeferRefresh())
        {
            foreach (var (file, number) in SequenceNumbering.Plan(files, first))
                file.SetValue("Number", number);
        }
        ViewModel.RefreshEditor();
        ViewModel.StatusText = files.Count == 1 ? $"Numbered {first}" : $"Numbered {files.Count} books, {first} to {first + files.Count - 1}";
    }

    public async Task ExtractSummaryHeaderAsync()
    {
        var targets = ViewModel.SelectedFiles.Count > 0
            ? ViewModel.SelectedFiles.ToList()
            : ViewModel.OpenFiles.ToList();

        if (targets.Count == 0)
        {
            await MessageDialog.ShowAsync(Owner, "Extract Publisher/Year from Summary",
                "Open an archive first.");
            return;
        }

        int changed;
        using (ViewModel.History.Begin("Extract Publisher/Year from Summary"))
        using (ViewModel.DeferRefresh())
            changed = targets.Count(ApplySummaryHeader);
        ViewModel.RefreshEditor();

        if (changed == 0)
        {
            await MessageDialog.ShowAsync(Owner, "Extract Publisher/Year from Summary",
                $"No \"Publisher - Year\" header was found in {targets.Count} file(s).\n\n"
                + "This looks for a line like \"DC Comics - 1995\" that stands alone at the top of "
                + "the summary, followed by a blank line.");
            return;
        }

        ViewModel.StatusText = changed == 1
            ? "Extracted a publisher/year header from 1 file - not yet saved"
            : $"Extracted publisher/year headers from {changed} files - not yet saved";
    }

    /// <summary>
    /// Lifts a "Publisher - Year" header out of the Summary and into those fields. Only fields that
    /// are actually empty get filled, so existing metadata always wins; the header is stripped from
    /// the summary either way, since once the values are in their proper fields the line is noise.
    /// Applied through SetValue, which leaves the file dirty so the change is visible in the editor
    /// and can be reverted. Returns true if the file was changed.
    /// </summary>
    private static bool ApplySummaryHeader(ComicFileViewModel file)
    {
        if (!SummaryHeaderParser.TryParse(file.GetValue("Summary"), out var header))
            return false;

        if (string.IsNullOrWhiteSpace(file.GetValue("Publisher")))
            file.SetValue("Publisher", header.Publisher);
        if (string.IsNullOrWhiteSpace(file.GetValue("Year")))
            file.SetValue("Year", header.Year);

        file.SetValue("Summary", header.Summary);
        return true;
    }

    //Avalonia's clipboard: SetTextAsync/TryGetTextAsync are ClipboardExtensions methods, not IClipboard members directly
    public async Task CopyXmlAsync()
    {
        var file = ViewModel.CurrentFile;
        if (file is null)
            return;
        if (Top?.Clipboard is not { } clipboard)
            return;
        await clipboard.SetTextAsync(ComicInfoXml.ToDisplayString(file.RawXml, file.BuildWriteValues()));
        ViewModel.StatusText = "ComicInfo.xml copied to clipboard";
    }

    //the book's ComicInfo.xml as editable text; Apply replaces its metadata, like a paste, as one undoable edit
    public async Task ViewRawXmlAsync()
    {
        var file = ViewModel.CurrentFile;
        if (file is null)
            return;

        var xml = ComicInfoXml.ToDisplayString(file.RawXml, file.BuildWriteValues());
        var values = await RawXmlDialog.ShowAsync(Owner, file.FileName, file.RawXml, xml);
        if (values is null)
            return;

        //text left as it was is not an edit
        if (ComicInfoXml.ToDisplayString(file.RawXml, values) == xml)
            return;

        ViewModel.RegisterExtrasFrom(values.Keys);
        using (ViewModel.History.Begin("Edit raw XML"))
            file.ReplaceCurrentValues(values);
        ViewModel.RefreshEditor();
        ViewModel.StatusText = $"Metadata replaced from the XML ({values.Count} fields)";
    }

    public async Task PasteXmlAsync()
    {
        var file = ViewModel.CurrentFile;
        if (file is null)
            return;

        var clipboard = Top?.Clipboard;
        var text = clipboard is null ? null : await clipboard.TryGetTextAsync();
        if (string.IsNullOrEmpty(text))
        {
            await MessageDialog.ShowAsync(Owner, "Paste XML", "The clipboard does not contain any text.");
            return;
        }

        if (ComicInfoXml.FromEdited(file.RawXml, text, out var problem) is not { } values)
        {
            await MessageDialog.ShowAsync(Owner, "Paste XML", "The clipboard text can't be used. " + problem);
            return;
        }
        //only the fields are pasted: another book's page list would be wrong for this one
        values.Remove(ComicInfoXml.EditedXmlTag);

        ViewModel.RegisterExtrasFrom(values.Keys);
        using (ViewModel.History.Begin("Paste ComicInfo.xml"))
            file.ReplaceCurrentValues(values);
        ViewModel.RefreshEditor();
        ViewModel.StatusText = $"Metadata replaced from clipboard ({values.Count} fields)";
    }

    //frees what in-place saves left behind; the book's contents and any unsaved edits aren't touched
    public Task CompactAsync() => WhileNotSavingAsync(async () =>
    {
        var files = ViewModel.SelectedFiles.Where(f => f.Format == ArchiveFormat.Cbz).ToList();
        if (files.Count == 0)
        {
            ViewModel.StatusText = "Select one or more CBZ files to compact";
            return false;
        }

        var progress = new ProgressDialog("Compacting", files.Count);
        progress.ShowNonBlocking(Owner);
        long freed = 0;
        var done = 0;
        var failures = new List<string>();
        foreach (var file in files)
        {
            if (progress.IsCancelled)
                break;
            progress.Report(done + 1, files.Count, file.FileName);
            try
            {
                var path = file.Path;
                freed += await Task.Run(() => file.ChangedOnDisk()
                    ? throw new IOException("Changed by another program since it was opened - use Revert first")
                    : Archive.Compact(path));
                file.DiskChangedByUs();
                done++;
            }
            catch (Exception ex)
            {
                Log.Error($"Could not compact '{file.Path}'", ex);
                failures.Add($"{file.FileName}: {ex.Message}");
            }
        }
        progress.Complete();

        ViewModel.StatusText = $"Compacted {done} file{(done == 1 ? "" : "s")}, {Math.Max(0, freed) / 1024.0:0.#} KB freed";
        if (failures.Count > 0)
            await MessageDialog.ShowAsync(Owner, "Some files could not be compacted", string.Join("\n", failures));
        return failures.Count == 0;
    });

    public async Task FindReplaceAsync()
    {
        if (ViewModel.OpenFiles.Count == 0)
            return;

        var edits = await FindReplaceDialog.ShowAsync(
            Owner, Schema, ViewModel.SelectedFiles.ToList(), ViewModel.OpenFiles.ToList());
        if (edits is null || edits.Count == 0)
            return;

        //possibly thousands of books in one go: one undo step, one refresh
        using (ViewModel.History.Begin("Find & Replace"))
        using (ViewModel.DeferRefresh())
        {
            foreach (var edit in edits)
                edit.File.SetValue(edit.Tag, edit.NewValue);
        }

        ViewModel.RefreshEditor();
        var books = edits.Select(e => e.File).Distinct().Count();
        ViewModel.StatusText = $"Replaced text in {books} file{(books == 1 ? "" : "s")}";
    }

    //---------------------------------------------------------------- renaming files

    //renames the selected books' files (every open book when none is selected) from their metadata.
    //the dialog shows each new name first; nothing is overwritten, and contents aren't touched
    public async Task RenameFilesAsync()
    {
        var targets = ViewModel.SelectedFiles.Count > 0
            ? ViewModel.SelectedFiles.ToList()
            : ViewModel.OpenFiles.ToList();
        if (targets.Count == 0)
        {
            await MessageDialog.ShowAsync(Owner, "Rename Files from Metadata", "Open an archive first.");
            return;
        }

        var chosen = await RenameFilesDialog.ShowAsync(Owner, targets, Settings.Settings.RenameTemplate,
            ViewModel.SelectedFiles.Count > 0);
        if (chosen is not { } rename)
            return;

        if (rename.Template != Settings.Settings.RenameTemplate)
        {
            Settings.Settings.RenameTemplate = rename.Template;
            Settings.Save();
        }

        var byPath = targets.ToDictionary(f => f.Path, PathComparison.Comparer);
        var renamed = 0;
        var failures = new List<string>();
        foreach (var item in rename.Items.Where(i => i.Status == RenameStatus.Ready))
        {
            if (!byPath.TryGetValue(item.OldPath, out var file))
                continue;
            try
            {
                //checked again at the moment of the move: the preview may be minutes old
                await Task.Run(() =>
                {
                    if (!PathComparison.Same(item.OldPath, item.NewPath) && File.Exists(item.NewPath))
                        throw new IOException("A file with this name is already there");
                    File.Move(item.OldPath, item.NewPath);
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Could not rename '{item.OldPath}' to '{item.NewPath}'", ex);
                failures.Add($"{item.OldName}: {ex.Message}");
                continue;
            }

            //the draft and the recent entry were filed under the old name
            _autosave.Clear(item.OldPath);
            _autosavedVersion.Remove(file);
            var recent = Settings.Settings.RecentFiles.FindIndex(p => PathComparison.Same(p, item.OldPath));
            if (recent >= 0)
                Settings.Settings.RecentFiles[recent] = item.NewPath;
            file.Rename(item.NewPath);
            renamed++;
        }

        if (renamed > 0)
        {
            Settings.Save();
            RaiseRecentFilesChanged();
            ViewModel.FileRenamed();
            ViewModel.RefreshEditor();
        }
        ViewModel.StatusText = renamed == 1 ? "Renamed 1 file" : $"Renamed {renamed} files";
        if (failures.Count > 0)
            await MessageDialog.ShowAsync(Owner, "Some files could not be renamed", string.Join("\n", failures));
    }

    /// <summary>
    /// Makes a cbz beside each selected cbr and carries on with that one, unsaved edits included. The
    /// cbr files stay where they are.
    /// </summary>
    public Task ConvertToCbzAsync() => WhileNotSavingAsync(async () =>
    {
        var files = ViewModel.SelectedFiles.Where(f => f.Format == ArchiveFormat.Cbr && ArchiveStorage.Current.IsFile(f.Path)).ToList();
        if (files.Count == 0)
        {
            ViewModel.StatusText = "Select one or more CBR files to convert";
            return false;
        }
        if (!await ConfirmDialog.ShowAsync(Owner, "Convert to CBZ",
                $"Make a CBZ copy of {(files.Count == 1 ? files[0].FileName : $"{files.Count} books")}, in the same folder?\n\n"
                + "Every page is compared with the original before the new file is kept. The CBR stays where it is, "
                + "and the list switches to the new CBZ, with any unsaved edits saved in it.", "Convert"))
            return false;

        var progress = new ProgressDialog("Converting to CBZ", files.Count);
        progress.ShowNonBlocking(Owner);
        var done = 0;
        var failures = new List<string>();
        foreach (var file in files)
        {
            if (progress.IsCancelled)
                break;
            progress.Report(done + failures.Count + 1, files.Count, file.FileName);
            var source = file.Path;
            var target = Path.ChangeExtension(source, ".cbz");
            try
            {
                var written = file.BuildWriteValues();
                var xml = ComicInfoXml.Build(file.RawXml, written);
                await Task.Run(() => Archive.ConvertToCbz(source, target, xml, progress.Token));
                file.MarkSaved(xml, target, ArchiveFormat.Cbz, written);
                DropDraft(file, source);
                Settings.AddRecentFile(target);
                done++;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Error($"Could not convert '{source}'", ex);
                failures.Add($"{file.FileName}: {ex.Message}");
            }
        }
        progress.Complete();

        RaiseRecentFilesChanged();
        ViewModel.FileRenamed();
        ViewModel.RefreshEditor();
        ViewModel.StatusText = $"Converted {done} of {files.Count} to CBZ";
        if (failures.Count > 0)
            await MessageDialog.ShowAsync(Owner, "Some books could not be converted", string.Join("\n\n", failures));
        return failures.Count == 0;
    });

    /// <summary>Reads every page of the selected books, looking for damage. Changes nothing.</summary>
    public async Task CheckHealthAsync()
    {
        var files = ViewModel.SelectedFiles.ToList();
        if (files.Count == 0)
        {
            ViewModel.StatusText = "Select the books to check first";
            return;
        }

        var progress = new ProgressDialog("Checking for damage", files.Count);
        progress.ShowNonBlocking(Owner);
        var report = new List<string>();
        var done = 0;
        try
        {
            foreach (var file in files)
            {
                progress.Report(done + 1, files.Count, file.FileName);
                var path = file.Path;
                var problems = await Task.Run(() => _health.Check(path, progress.Token), progress.Token);
                done++;
                if (problems.Count > 0)
                    report.Add($"{file.FileName}\n" + string.Join("\n", problems.Take(10).Select(p => "• " + p))
                        + (problems.Count > 10 ? $"\n• …and {problems.Count - 10} more" : ""));
            }
        }
        catch (OperationCanceledException)
        {
            //what was found so far is still worth showing
        }
        progress.Complete();

        var looked = done == files.Count ? $"{done} book{(done == 1 ? "" : "s")} checked" : $"Stopped after {done} of {files.Count} books";
        ViewModel.StatusText = $"{looked}, {(report.Count == 0 ? "no damage found" : $"{report.Count} with problems")}";
        await MessageDialog.ShowAsync(Owner, "Check for Damage", report.Count == 0
            ? $"{looked}. No damage found."
            : $"{looked}, {report.Count} with problems:\n\n" + string.Join("\n\n", report));
    }

    public async Task ValidateAllAsync()
    {
        if (ViewModel.OpenFiles.Count == 0)
            return;

        var allErrors = ViewModel.OpenFiles
            .SelectMany(f => Validation.Validate(f.FileName, f.CurrentValues))
            .ToList();

        if (allErrors.Count == 0)
        {
            await MessageDialog.ShowAsync(Owner, "Validate All Open Files",
                $"No problems found across {ViewModel.OpenFiles.Count} open file(s).");
            return;
        }

        var summary = string.Join("\n\n", allErrors.Select(err =>
            $"{err.FileName} - {err.Label}\n{err.Problem}\nFix: {err.Suggestion}"));
        await MessageDialog.ShowAsync(Owner, "Validate All Open Files",
            $"{allErrors.Count} problem(s) across {ViewModel.OpenFiles.Count} open file(s):\n\n{summary}");
    }

    //the source's values for the chosen fields go to every target
    /// <summary>Removes or reorders one book's pages, into a new book; the original is only read.</summary>
    public async Task EditPagesAsync()
    {
        if (ViewModel.CurrentFile is not { } file || ViewModel.IsBatchMode)
        {
            await MessageDialog.ShowAsync(Owner, "Edit Pages", "Select a single archive in the file list first.");
            return;
        }
        if (await EditPagesDialog.ShowAsync(Owner, file, Archive) is not { } pages)
            return;

        var source = file.Path;
        var destination = await PickCbzDestinationAsync(source, "Save the new book as",
            Path.GetFileNameWithoutExtension(file.FileName) + " (edited)", "Edit pages");
        if (destination is null)
            return;

        var progress = new ProgressDialog("Writing the new book", 1);
        progress.ShowNonBlocking(Owner);
        progress.ShowWorking(ArchiveStorage.Current.Name(destination));
        try
        {
            //edits not saved yet go into the new book, and stay unsaved in this one
            var xml = ComicInfoXml.WithPages(ComicInfoXml.Build(file.RawXml, file.BuildWriteValues()),
                pages.Select(p => p.Index).ToList());
            var keys = pages.Select(p => p.Key).ToList();
            await Task.Run(() => _combine.Rearrange(source, destination, keys, xml, progress.Token));
        }
        catch (OperationCanceledException)
        {
            ViewModel.StatusText = "Edit Pages cancelled - nothing was written";
            return;
        }
        catch (Exception ex)
        {
            Log.Error($"Could not write the edited pages of '{source}'", ex);
            progress.Complete();
            await MessageDialog.ShowAsync(Owner, "Edit Pages failed", ex.Message);
            return;
        }
        finally
        {
            progress.Complete();
        }

        await OpenPathsAsync(new List<string> { destination });
        if (ViewModel.FindByPath(destination) is not { } opened)
            return;
        EditRequested?.Invoke(new[] { opened });
        var count = pages.Count.ToString();
        var counted = opened.GetValue("PageCount").Length > 0 && opened.GetValue("PageCount") != count;
        if (counted)
            using (ViewModel.History.Begin("Edit Pages"))
                opened.SetValue("PageCount", count);
        ViewModel.RefreshEditor();
        ViewModel.StatusText = $"{pages.Count} pages written to {opened.FileName} - original untouched"
            + (counted ? "; its new Page Count isn't saved yet" : "");
    }

    /// <summary>Looks through every open book for copies of the same one, and selects those chosen.</summary>
    public async Task FindDuplicatesAsync()
    {
        var files = ViewModel.OpenFiles.ToList();
        var progress = new ProgressDialog("Looking for duplicates", files.Count);
        var search = Task.Run(() => DuplicateFinder.Find(files, Archive.PageSignature,
            (current, total, name) => Dispatcher.UIThread.Post(() => progress.Report(current, total, name)), progress.Token));
        if (await Task.WhenAny(search, Task.Delay(400)) != search)
            progress.ShowNonBlocking(Owner);

        List<DuplicateGroup> groups;
        try
        {
            groups = await search;
        }
        catch (OperationCanceledException)
        {
            ViewModel.StatusText = "Search for duplicates cancelled";
            return;
        }
        finally
        {
            progress.Complete();
        }

        if (groups.Count == 0)
        {
            await MessageDialog.ShowAsync(Owner, "Duplicates",
                $"No duplicates among the {files.Count} open book{(files.Count == 1 ? "" : "s")}. Open a folder first to look through all of it.");
            return;
        }
        if (await DuplicatesDialog.ShowAsync(Owner, groups) is not { Count: > 0 } chosen)
            return;

        //a book hidden by a filter can't be selected
        ViewModel.FileFilterText = "";
        ViewModel.ListFilter = ListFilter.Everything;
        EditRequested?.Invoke(chosen);
        ViewModel.StatusText = $"{chosen.Count} duplicate{(chosen.Count == 1 ? "" : "s")} selected";
    }

    public async Task SaveTemplateAsync()
    {
        if (ViewModel.CurrentFile is not { } file || ViewModel.IsBatchMode)
        {
            ViewModel.StatusText = "Select the one book whose values the template should keep";
            return;
        }
        if (Schema.Fields.All(f => file.GetValue(f.Tag).Length == 0))
        {
            ViewModel.StatusText = $"{file.FileName} has no values to keep in a template";
            return;
        }
        if (await CopyFieldsDialog.ShowForTemplateAsync(Owner, file, Schema) is not var (name, tags))
            return;
        if (_templates.Names.Contains(name, StringComparer.OrdinalIgnoreCase)
            && !await ConfirmDialog.ShowAsync(Owner, "Replace template", $"Replace the template '{name}'?", "Replace"))
            return;
        ViewModel.StatusText = _templates.Save(name, tags.ToDictionary(t => t, file.GetValue))
            ? $"Template '{name}' saved"
            : "The template couldn't be saved - the log has the details";
    }

    public async Task ApplyTemplateAsync()
    {
        var files = ViewModel.SelectedFiles.ToList();
        if (files.Count == 0)
        {
            ViewModel.StatusText = "Select the books to use a template on first";
            return;
        }
        if (_templates.Names.Count == 0)
        {
            await MessageDialog.ShowAsync(Owner, "Apply Template",
                "There are no templates yet. Fill in a book, then use Save as Template to keep the values you want to reuse.");
            return;
        }
        if (await ApplyTemplateDialog.ShowAsync(Owner, _templates, Schema) is not var (name, onlyEmpty))
            return;

        var values = _templates.Get(name);
        var changed = 0;
        ViewModel.RegisterExtrasFrom(values.Keys);
        using (ViewModel.History.Begin("Apply Template"))
        using (ViewModel.DeferRefresh())
        {
            foreach (var file in files)
            {
                var wanted = values.Where(v => file.GetValue(v.Key) != v.Value && !(onlyEmpty && file.GetValue(v.Key).Length > 0)).ToList();
                foreach (var (tag, value) in wanted)
                    file.SetValue(tag, value);
                if (wanted.Count > 0)
                    changed++;
            }
        }
        ViewModel.RefreshEditor();
        ViewModel.StatusText = $"'{name}' changed {changed} of {files.Count} book{(files.Count == 1 ? "" : "s")}";
    }

    public async Task CopyFieldsAsync(ComicFileViewModel source, IReadOnlyList<ComicFileViewModel> targets)
    {
        if (targets.Count == 0)
        {
            ViewModel.StatusText = "Select multiple files, then pick one to copy its fields to the rest";
            return;
        }

        var tags = await CopyFieldsDialog.ShowAsync(Owner, source, targets.Count, Schema);
        if (tags is null || tags.Count == 0)
            return;

        using (ViewModel.History.Begin("Copy Fields"))
        using (ViewModel.DeferRefresh())
        {
            foreach (var target in targets)
                foreach (var tag in tags)
                    target.SetValue(tag, source.GetValue(tag));
        }

        ViewModel.RefreshEditor();
        ViewModel.StatusText = $"Copied {tags.Count} field{(tags.Count == 1 ? "" : "s")} "
            + $"from '{source.FileName}' to {targets.Count} file{(targets.Count == 1 ? "" : "s")}";
    }

    //true if the columns changed and were saved
    public async Task<bool> ChooseColumnsAsync()
    {
        var chosen = await ChooseColumnsDialog.ShowAsync(Owner, Settings.Settings.GridColumns, Schema);
        if (chosen is null)
            return false;
        Settings.Settings.GridColumns = chosen;
        Settings.Save();
        return true;
    }

    //---------------------------------------------------------------- settings and help

    public async Task SettingsAsync()
    {
        var (saved, resetToDefaults) = await SettingsDialog.ShowAsync(Owner, Settings, Archive, ComicVine, ComicVineCache, Theme, Log,
            UpdatesSupported, ApplySettingsToView);
        if (!saved && !resetToDefaults)
            return;
        ApplySettingsToView();
    }

    //pushes saved settings into the theme and the view model
    public void ApplySettingsToView()
    {
        Theme.Apply(Settings.Settings.Theme);
        ViewModel.EditorFontSize = Settings.Settings.EditorFontSize;
        ViewModel.OnlineLookupEnabled = Settings.Settings.ComicVineEnabled;
        ViewModel.EditorFontFamily = Settings.Settings.EditorFontFamily;
        ViewModel.EditorFieldsMaxWidth = Settings.Settings.EditorFieldsFillWidth ? double.PositiveInfinity : 780;
        ViewModel.ApplyDensitySetting(Settings.Settings.CompactDensity);
        //a lower "max recent files" has already shortened the list
        RaiseRecentFilesChanged();
        SettingsApplied?.Invoke(this, EventArgs.Empty);
    }

    public Task AboutAsync() => AboutDialog.ShowAsync(Owner);

    //new features and changes per release, bundled with the app (Assets/WhatsNew.txt)
    public static string WhatsNewText()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://cbzLab.UI/Assets/WhatsNew.txt"));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }

    public Task WhatsNewAsync() => MessageDialog.ShowAsync(Owner, "What's New", WhatsNewText());

    //---------------------------------------------------------------- combine

    //the one feature that writes page images, and only ever into a NEW archive - the
    //selected sources are opened read-only and left untouched on disk
    public async Task CombineArchivesAsync()
    {
        var selected = ViewModel.SelectedFiles.ToList();
        if (selected.Count < 2)
        {
            await MessageDialog.ShowAsync(Owner, "Combine Archives",
                "Select two or more archives in the file list first - they'll be joined into one "
                + "new CBZ, in an order you choose.");
            return;
        }

        //combining reads from disk, so anything edited but not yet saved wouldn't make it in
        var dirty = selected.Where(f => f.IsDirty).Select(f => f.FileName).ToList();
        if (dirty.Count > 0)
        {
            var proceed = await ConfirmDialog.ShowAsync(Owner, "Unsaved changes",
                "These files have unsaved edits, which won't be included - combining reads each "
                + "archive from disk:\n\n" + string.Join("\n", dirty)
                + "\n\nCombine using the versions currently on disk?", "Combine Anyway");
            if (!proceed)
                return;
        }

        var ordered = await CombineArchivesDialog.ShowAsync(Owner, selected
            .Select(f => new CombineCandidate(f.Path, f.FileName, f.DetectedPageCount))
            .ToList());
        if (ordered is null || ordered.Count < 2)
            return;

        var destination = await PickCombineDestinationAsync(ordered[0].Path);
        if (destination is null)
            return;

        var sourcePaths = ordered.Select(o => o.Path).ToList();
        var progress = new ProgressDialog("Combining archives", sourcePaths.Count + 1);
        progress.ShowNonBlocking(Owner);

        CombineOutcome outcome;
        try
        {
            outcome = await Task.Run(() => _combine.Combine(sourcePaths, destination,
                (current, total, label) => Dispatcher.UIThread.Post(() => progress.Report(current, total, label)),
                progress.Token));
        }
        catch (OperationCanceledException)
        {
            progress.Complete();
            ViewModel.StatusText = "Combine cancelled - nothing was written";
            return;
        }
        catch (Exception ex)
        {
            progress.Complete();
            Log.Error($"Failed to combine {sourcePaths.Count} archives into '{destination}'", ex);
            await MessageDialog.ShowAsync(Owner, "Combine failed", ex.Message);
            return;
        }
        progress.Complete();

        await OpenPathsAsync(new List<string> { outcome.OutputPath });
        var combined = ViewModel.FindByPath(outcome.OutputPath);
        if (combined is null)
        {
            ViewModel.StatusText =
                $"Combined {outcome.SourceCount} archives into {ArchiveStorage.Current.Name(outcome.OutputPath)}";
            return;
        }

        EditRequested?.Invoke(new[] { combined });
        using (ViewModel.History.Begin("Combine Archives"))
            ApplyPostCombineMetadata(combined, outcome.TotalPages);
        ViewModel.RefreshEditor();
        ViewModel.StatusText =
            $"Combined {outcome.SourceCount} archives into {combined.FileName} ({outcome.TotalPages} pages) - "
            + "metadata updated but not yet saved";
    }

    private async Task<string?> PickCombineDestinationAsync(string firstSourcePath)
    {
        //the joined book is no longer "part 1", so the suggested name drops that marker
        var suggested = CombineService.TrimPartSuffix(
            Path.GetFileNameWithoutExtension(ArchiveStorage.Current.Name(firstSourcePath)));
        return await PickCbzDestinationAsync(firstSourcePath, "Save combined archive as", suggested, "Combine");
    }

    //cbz only: a cbr output would need the external rar tool, and cbz is the right container for a
    //repacked book anyway. starts beside the source where the source is a file
    private async Task<string?> PickCbzDestinationAsync(string besidePath, string title, string suggested, string actionName)
    {
        if (Top is not { } topLevel)
            return null;

        var sourceDir = ArchiveStorage.Current.IsFile(besidePath) ? Path.GetDirectoryName(besidePath) : null;
        var startLocation = await StartFolderAsync(topLevel, sourceDir, $"{actionName.ToLowerInvariant()} output folder");

        try
        {
            var target = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggested,
                SuggestedStartLocation = startLocation,
                DefaultExtension = "cbz",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("Comic ZIP archive") { Patterns = new[] { "*.cbz" } },
                },
            });
            if (target is null)
                return null;

            //the picker confirms replacing a file on disk, but not one that's open here: its entry in the
            //list would go on describing the book that was there before
            var path = ArchiveStorage.IdOf(target.Path);
            if (ViewModel.FindByPath(path) is null)
                return path;
            await MessageDialog.ShowAsync(Owner, "Can't save there",
                $"{ArchiveStorage.Current.Name(path)} is also open here. Close it first, or choose another name.");
            return null;
        }
        catch (Exception ex)
        {
            Log.Error($"{actionName} output picker failed", ex);
            ViewModel.StatusText = $"{actionName} failed: {ex.Message}";
            return null;
        }
    }

    //left dirty on purpose: the user sees exactly what changed and can Revert it, rather than
    //having the app quietly rewrite metadata behind them
    private static void ApplyPostCombineMetadata(ComicFileViewModel file, int totalPages)
    {
        file.DetectedPageCount = totalPages;
        file.SetValue("PageCount", totalPages.ToString());

        foreach (var tag in new[] { "Title", "Series" })
        {
            var current = file.GetValue(tag);
            var trimmed = CombineService.TrimPartSuffix(current);
            if (trimmed != current)
                file.SetValue(tag, trimmed);
        }
    }

    //---------------------------------------------------------------- footer trimming

    //95 measured comfortably past the visually-lossless mark on real pages while keeping the file
    //smaller than a lossless re-encode would; only the cropped pages are re-encoded at all
    private const int JpegQuality = 95;

    //the only path in the app that re-encodes page images; it always writes a new archive and
    //leaves the source untouched: page images are never modified in place
    public async Task TrimFootersAsync()
    {
        var file = ViewModel.CurrentFile;
        if (file is null || ViewModel.IsBatchMode)
        {
            await MessageDialog.ShowAsync(Owner, "Trim Branding Footers",
                "Select a single archive in the file list first.");
            return;
        }

        var scanProgress = new ProgressDialog($"Scanning {file.FileName}", Math.Max(1, file.DetectedPageCount));
        scanProgress.ShowNonBlocking(Owner);

        FooterScan scan;
        try
        {
            var path = file.Path;
            scan = await Task.Run(() => _footerTrim.Scan(path,
                (current, _, label) => Dispatcher.UIThread.Post(
                    () => scanProgress.Report(current, Math.Max(current, file.DetectedPageCount), label)),
                scanProgress.Token));
        }
        catch (OperationCanceledException)
        {
            scanProgress.Complete();
            ViewModel.StatusText = "Scan cancelled";
            return;
        }
        catch (Exception ex)
        {
            scanProgress.Complete();
            Log.Error($"Footer scan failed for '{file.Path}'", ex);
            await MessageDialog.ShowAsync(Owner, "Scan failed", ex.Message);
            return;
        }
        scanProgress.Complete();

        if (!scan.FoundAny)
        {
            await MessageDialog.ShowAsync(Owner, "Trim Branding Footers",
                $"No branding footer was found across {scan.PagesScanned} pages in {file.FileName}.\n\n"
                + "This looks for a consistent two-tone bar along the bottom edge - a footer that "
                + "varies from page to page, or blends into the artwork, won't be picked up.");
            return;
        }

        var chosen = await TrimFootersDialog.ShowAsync(Owner, scan, file.FileName);
        if (chosen is null || chosen.Count == 0)
            return;

        var destination = await PickCbzDestinationAsync(file.Path, "Save trimmed archive as",
            Path.GetFileNameWithoutExtension(ArchiveStorage.Current.Name(file.Path)) + " (trimmed)", "Trim");
        if (destination is null)
            return;

        var trimProgress = new ProgressDialog("Trimming footers", Math.Max(1, scan.PagesScanned));
        trimProgress.ShowNonBlocking(Owner);

        int trimmed;
        try
        {
            var source = file.Path;
            var keys = chosen.ToHashSet();
            var band = scan.BandHeight;
            trimmed = await Task.Run(() => _footerTrim.Trim(source, destination, keys, band, JpegQuality,
                (current, _, label) => Dispatcher.UIThread.Post(
                    () => trimProgress.Report(current, Math.Max(current, scan.PagesScanned), label)),
                trimProgress.Token));
        }
        catch (OperationCanceledException)
        {
            trimProgress.Complete();
            ViewModel.StatusText = "Trim cancelled - nothing was written";
            return;
        }
        catch (Exception ex)
        {
            trimProgress.Complete();
            Log.Error($"Footer trim failed for '{file.Path}'", ex);
            await MessageDialog.ShowAsync(Owner, "Trim failed", ex.Message);
            return;
        }
        trimProgress.Complete();

        await OpenPathsAsync(new List<string> { destination });
        var opened = ViewModel.FindByPath(destination);
        if (opened is not null)
            EditRequested?.Invoke(new[] { opened });

        ViewModel.StatusText =
            $"Trimmed {trimmed} footer(s) into {ArchiveStorage.Current.Name(destination)} - original untouched";
    }
}
