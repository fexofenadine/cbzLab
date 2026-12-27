using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using SharpCompress.Readers;

namespace cbzLab.Services;

public enum ArchiveFormat { Cbz, Cbr, Unknown }

/// <summary>Result of opening an archive.</summary>
public record ArchiveReadResult(byte[]? ComicInfoXml, int ImagePageCount, ArchiveFormat Format, byte[]? CoverBytes);

/// <summary>All archive i/o. CBZ read/written natively; CBR read via SharpCompress, written via an external tool. Saves are temp-file-then-atomic-replace.</summary>
public class ArchiveService
{
    private const string ComicInfoName = ArchiveEntries.ComicInfoName;

    private readonly SettingsService _settings;
    private readonly SchemaService _schema;
    private readonly LogService _log;
    private readonly ThumbnailCache _thumbnails;

    public ArchiveService(SettingsService settings, SchemaService schema, LogService log)
    {
        _settings = settings;
        _schema = schema;
        _log = log;
        _thumbnails = new ThumbnailCache(Path.Combine(settings.ConfigDir, ThumbnailCache.FolderName), log);
    }

    //---------------------------------------------------------------- reading

    //cover is picked by natural-sorted filename, not archive storage order - storage order
    //doesn't reliably match page order on a repacked archive.
    //includeCover: false skips reading the cover, used by bulk imports, which fetch covers lazily
    //per visible row instead.
    //A zip is read through its central directory, touching only ComicInfo.xml and the cover rather
    //than streaming every page of the archive; anything that path can't handle (a damaged central
    //directory, say) falls back to the full streaming read, which is also how rar is always read
    public ArchiveReadResult Read(string path, bool includeCover = true) => Read(path, includeCover, coverChoice: null);

    private ArchiveReadResult Read(string path, bool includeCover, string? coverChoice) => Open(path, "read",
        zip => ReadZip(zip, includeCover, coverChoice),
        (stream, format) => ReadStreaming(stream, includeCover, format, coverChoice));

    /// <summary>
    /// Opens an archive once and hands it to whichever way of reading suits it: a zip through its central
    /// directory, and anything else, or a zip that fails that way, from start to end.
    /// </summary>
    private T Open<T>(string path, string what, Func<ZipArchive, T> quick, Func<Stream, ArchiveFormat, T> full)
    {
        using var stream = ArchiveStorage.Current.OpenRead(path);
        var format = SniffFormat(stream) ?? FormatByName(path);
        if (format == ArchiveFormat.Cbz)
        {
            try
            {
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
                return quick(zip);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warning($"Quick {what} of '{Path.GetFileName(path)}' failed, reading it in full instead: {ex.Message}");
                stream.Position = 0;
            }
        }
        return full(stream, format);
    }

    private static IReader StreamingReader(Stream stream) =>
        ReaderFactory.OpenReader(stream, new ReaderOptions { LeaveStreamOpen = true });

    private bool IsPage(string key)
    {
        var name = Path.GetFileName(key.Replace('\\', '/'));
        return name.Length > 0 && IsImage(name) && !IsJunkEntry(key);
    }

    //coverChoice: null takes the FrontCover the archive's own ComicInfo.xml names; otherwise it's the
    //open book's current, maybe unsaved, choice ("" for none), as ComicFileViewModel.CoverChoice gives it
    internal ArchiveReadResult ReadZip(ZipArchive zip, bool includeCover, string? coverChoice = null)
    {
        byte[]? xml = null;
        var images = new List<ZipArchiveEntry>();
        foreach (var entry in zip.Entries)
        {
            if (entry.Name.Length == 0)
                continue; //directory entry

            var name = Path.GetFileName(entry.FullName.Replace('\\', '/'));
            if (xml is null && name.Equals(ComicInfoName, StringComparison.OrdinalIgnoreCase))
                xml = ReadAll(entry);
            else if (IsImage(name) && !IsJunkEntry(entry.FullName))
                images.Add(entry);
        }

        byte[]? cover = null;
        if (includeCover && images.Count > 0)
            cover = ReadAll(PickCover(images, e => e.FullName, coverChoice ?? FrontCoverOf(xml)));

        return new ArchiveReadResult(xml, images.Count, ArchiveFormat.Cbz, cover);
    }

    //a page the book's own ComicInfo marks as its FrontCover beats the first/last setting: that's a
    //choice someone made for this book, the setting only a guess for books without one
    private T PickCover<T>(List<T> candidates, Func<T, string> key, string choice)
    {
        candidates.Sort((a, b) => NaturalCompare(key(a), key(b)));
        if (int.TryParse(choice, NumberStyles.None, CultureInfo.InvariantCulture, out var chosen) && chosen < candidates.Count)
            return candidates[chosen];
        return _settings.Settings.CoverSource == "last" ? candidates[^1] : candidates[0];
    }

    private static string FrontCoverOf(byte[]? xml) =>
        xml is not null && ComicInfoXml.Parse(xml).TryGetValue(ComicInfoXml.FrontCoverTag, out var v) ? v : "";

    /// <summary>
    /// Every page's entry key, in page order (natural-sorted, as the cover and ComicInfo's Image
    /// indexes count them). Reads only the central directory of a zip; a rar is scanned in full.
    /// </summary>
    public List<string> ListPages(string path)
    {
        var keys = Open(path, "page list",
            zip => zip.Entries.Select(e => e.FullName).Where(IsPage).ToList(),
            (stream, _) =>
            {
                var found = new List<string>();
                using var reader = StreamingReader(stream);
                while (reader.MoveToNextEntry())
                {
                    if (!reader.Entry.IsDirectory && reader.Entry.Key is { } key && IsPage(key))
                        found.Add(key);
                }
                return found;
            });
        keys.Sort(NaturalCompare);
        return keys;
    }

    /// <summary>
    /// The same text for two books with the same pages, whatever the pages are called. Taken from the
    /// checksums in a zip's directory, so no page is read; null for a rar or a book that can't be opened.
    /// </summary>
    public string? PageSignature(string path)
    {
        try
        {
            using var stream = ArchiveStorage.Current.OpenRead(path);
            if (SniffFormat(stream) != ArchiveFormat.Cbz)
                return null;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var pages = zip.Entries.Where(e => IsPage(e.FullName)).Select(e => $"{e.Crc32:x8}{e.Length:x}").Order(StringComparer.Ordinal);
            return string.Join(',', pages);
        }
        catch (Exception ex)
        {
            _log.Warning($"Could not compare the pages of '{path}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Hands each page's bytes to <paramref name="onPage"/> as (entry key, bytes), in one pass over the
    /// archive: page order for a zip, storage order for a rar (whose reader only goes forwards).
    /// Stops early when cancelled.
    /// </summary>
    public void ReadPages(string path, Action<string, byte[]> onPage, CancellationToken cancel)
    {
        Queue<string>? keys = null;
        ReadPages(path, zip =>
        {
            if (keys is null)
            {
                var pages = zip.Entries.Select(e => e.FullName).Where(IsPage).ToList();
                pages.Sort(NaturalCompare);
                keys = new Queue<string>(pages);
            }
            return keys.TryDequeue(out var key) ? key : null;
        }, onPage, cancel);
    }

    /// <summary>
    /// As above, but from a zip only the pages <paramref name="next"/> asks for, until it gives null: it is
    /// asked again after each page, so it can follow what's on screen. A rar can only be read from start to
    /// end, so there every page is handed over whatever was asked for.
    /// </summary>
    public void ReadPages(string path, Func<string?> next, Action<string, byte[]> onPage, CancellationToken cancel) =>
        ReadPages(path, _ => next(), onPage, cancel);

    private void ReadPages(string path, Func<ZipArchive, string?> next, Action<string, byte[]> onPage, CancellationToken cancel) =>
        Open(path, "page read",
            zip =>
            {
                Dictionary<string, ZipArchiveEntry>? byKey = null;
                while (next(zip) is { } key)
                {
                    cancel.ThrowIfCancellationRequested();
                    byKey ??= zip.Entries.GroupBy(e => e.FullName).ToDictionary(g => g.Key, g => g.First());
                    onPage(key, ReadAll(byKey[key]));
                }
                return true;
            },
            (stream, _) =>
            {
                using var reader = StreamingReader(stream);
                while (reader.MoveToNextEntry())
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!reader.Entry.IsDirectory && reader.Entry.Key is { } key && IsPage(key))
                        onPage(key, ArchiveEntries.ReadCurrent(reader));
                }
                return true;
            });

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return ArchiveEntries.ReadAll(stream);
    }

    internal ArchiveReadResult ReadStreaming(Stream stream, bool includeCover, ArchiveFormat format, string? coverChoice = null)
    {
        byte[]? xml = null;
        var imageKeys = new List<string>();

        using (var reader = StreamingReader(stream))
        {
            while (reader.MoveToNextEntry())
            {
                var entry = reader.Entry;
                if (entry.IsDirectory || entry.Key is null)
                    continue;

                var name = Path.GetFileName(entry.Key.Replace('\\', '/'));
                if (xml is null && name.Equals(ComicInfoName, StringComparison.OrdinalIgnoreCase))
                    xml = ArchiveEntries.ReadCurrent(reader);
                else if (IsImage(name) && !IsJunkEntry(entry.Key))
                    imageKeys.Add(entry.Key);
            }
        }

        //the cover needs a second pass: which entry it is isn't known until every name has been
        //seen, and a sequential reader can't seek back to it
        var pages = imageKeys.Count;
        byte[]? cover = null;
        if (includeCover && pages > 0)
            cover = ExtractSingleEntry(stream, PickCover(imageKeys, key => key, coverChoice ?? FrontCoverOf(xml)));

        return new ArchiveReadResult(xml, pages, format, cover);
    }

    /// <summary>Extensions this app will attempt to open as a comic archive.</summary>
    public static bool IsSupportedArchive(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".cbz" or ".cbr" or ".zip" or ".rar";

    /// <summary>Extracts just the cover bytes, for a file whose metadata is already open.</summary>
    public byte[]? ReadCoverBytes(string path, string? coverChoice = null)
    {
        try
        {
            return Read(path, includeCover: true, coverChoice).CoverBytes;
        }
        catch (Exception ex)
        {
            _log.Warning($"Could not scan '{path}' for a cover: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// The cover at thumbnail size, from the local cache when this version of the file has been shown
    /// before: scrolling a list back and forth otherwise reads every cover from the archive again.
    /// </summary>
    public byte[]? ReadCoverThumbnail(string path, string coverChoice)
    {
        var key = _thumbnails.KeyFor(path, coverChoice, _settings.Settings.CoverSource);
        if (key is not null && _thumbnails.Get(key) is { } cached)
            return cached;

        var cover = ReadCoverBytes(path, coverChoice);
        if (cover is null || key is null || ThumbnailCache.Shrink(cover) is not { } small)
            return cover;
        _thumbnails.Put(key, small);
        return small;
    }

    /// <summary>Drops the least recently made thumbnails once there are too many. Slow; not for the ui thread.</summary>
    public void PruneThumbnails() => _thumbnails.Prune();

    //compares digit runs as numbers so "2.jpg" sorts before "10.jpg". Shared with
    //CombineService - page order must be derived the same way in both places.
    //walks both names as alternating text and digit runs without allocating: every sort of pages
    //or files runs this, tens of thousands of times on a big import
    public static int NaturalCompare(string a, string b)
    {
        var ia = 0;
        var ib = 0;
        while (true)
        {
            var textA = RunEnd(a, ia, digits: false);
            var textB = RunEnd(b, ib, digits: false);
            var cmp = a.AsSpan(ia, textA - ia).SequenceCompareTo(b.AsSpan(ib, textB - ib));
            if (cmp != 0)
                return cmp;
            ia = textA;
            ib = textB;

            //a name with runs left over sorts after one that has ended
            var endedA = ia >= a.Length;
            var endedB = ib >= b.Length;
            if (endedA || endedB)
                return (endedA ? 0 : 1) - (endedB ? 0 : 1);

            var digitsA = a.AsSpan(ia, RunEnd(a, ia, digits: true) - ia);
            var digitsB = b.AsSpan(ib, RunEnd(b, ib, digits: true) - ib);
            //a run too long for a long, or in another script's digits, falls back to text order
            cmp = long.TryParse(digitsA, NumberStyles.None, CultureInfo.InvariantCulture, out var na)
                  && long.TryParse(digitsB, NumberStyles.None, CultureInfo.InvariantCulture, out var nb)
                ? na.CompareTo(nb)
                : digitsA.SequenceCompareTo(digitsB);
            if (cmp != 0)
                return cmp;
            ia += digitsA.Length;
            ib += digitsB.Length;
        }
    }

    private static int RunEnd(string s, int start, bool digits)
    {
        while (start < s.Length && char.IsDigit(s[start]) == digits)
            start++;
        return start;
    }

    private byte[]? ExtractSingleEntry(Stream stream, string key)
    {
        try
        {
            stream.Position = 0;
            using var reader = StreamingReader(stream);
            while (reader.MoveToNextEntry())
            {
                if (!reader.Entry.IsDirectory && reader.Entry.Key == key)
                    return ArchiveEntries.ReadCurrent(reader);
            }
        }
        catch (Exception ex)
        {
            _log.Warning($"Failed to re-extract cover entry '{key}': {ex.Message}");
        }
        return null;
    }

    /// <summary>Determines format from magic bytes, falling back to extension.</summary>
    public static ArchiveFormat SniffFormat(string path)
    {
        try
        {
            using var stream = ArchiveStorage.Current.OpenRead(path);
            if (SniffFormat(stream) is { } format)
                return format;
        }
        catch
        {
            //fall through to extension guess
        }
        return FormatByName(path);
    }

    //leaves the stream back at its start
    private static ArchiveFormat? SniffFormat(Stream stream)
    {
        Span<byte> magic = stackalloc byte[4];
        var read = stream.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        return read < magic.Length ? null
            : magic.StartsWith("PK"u8) ? ArchiveFormat.Cbz
            : magic.SequenceEqual("Rar!"u8) ? ArchiveFormat.Cbr
            : null;
    }

    private static ArchiveFormat FormatByName(string path) =>
        Path.GetExtension(ArchiveStorage.Current.Name(path)).ToLowerInvariant() switch
        {
            ".cbz" or ".zip" => ArchiveFormat.Cbz,
            ".cbr" or ".rar" => ArchiveFormat.Cbr,
            _ => ArchiveFormat.Unknown,
        };

    /// <summary>
    /// Files an OS left in the archive that are never pages, even with an image extension: macOS's
    /// __MACOSX folder and its "._name.jpg" AppleDouble resource forks (metadata, not images), plus
    /// Finder/Explorer droppings. Counting them inflated page counts, could pick one as the cover,
    /// and Combine renumbered them into the joined book as broken pages. Shared by every service
    /// that decides what counts as a page.
    /// </summary>
    public static bool IsJunkEntry(string key)
    {
        var parts = key.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return false;
        if (parts.Any(p => p.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)))
            return true;
        var name = parts[^1];
        return name.StartsWith("._", StringComparison.Ordinal)
            || name.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
            || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsImage(string fileName) => ArchiveEntries.IsImage(fileName, _schema.Constraints.ImageExtensions);

    //---------------------------------------------------------------- saving

    public void Save(string sourcePath, string destPath, ArchiveFormat destFormat, byte[] xml)
    {
        if (destFormat == ArchiveFormat.Cbz)
            SaveAsCbz(sourcePath, destPath, xml);
        else
            SaveAsCbr(sourcePath, destPath, xml);
    }

    //where an in-place save keeps the bytes it replaces until it has finished (see ZipTailSave)
    public string SaveJournalDir => Path.Combine(_settings.ConfigDir, "save-journal");

    /// <summary>Restores any book whose in-place save was interrupted; the names of those restored.</summary>
    public IReadOnlyList<string> RecoverInterruptedSaves() =>
        ZipTailSave.Recover(SaveJournalDir, _log).Select(p => Path.GetFileName(p)!)
            .Concat(ArchiveStorage.Current.RecoverInterrupted()).ToList();

    //a cbz saved back onto itself only rewrites its tail when it can (ZipTailSave): on a network share
    //that's a few kilobytes instead of the whole book read and written again. otherwise it rebuilds as a
    //zip with the new xml, then atomically replaces the destination
    private void SaveAsCbz(string sourcePath, string destPath, byte[] xml)
    {
        if (ArchiveStorage.Current.IsFile(destPath)
            && PathComparison.Same(Path.GetFullPath(sourcePath), Path.GetFullPath(destPath))
            && ZipTailSave.TrySave(destPath, xml, SaveJournalDir, _log))
            return;
        RebuildCbz(sourcePath, destPath, xml);
    }

    private void RebuildCbz(string sourcePath, string destPath, byte[] xml)
    {
        var tempPath = ArchiveEntries.TempFor(destPath);
        try
        {
            using (var source = ArchiveStorage.Current.OpenRead(sourcePath))
            using (var output = File.Create(tempPath))
            {
                if (!ZipTailSave.TryRebuild(source, output, xml, DateTime.Now))
                {
                    source.Position = 0;
                    Repack(source, output, xml);
                }
            }

            ArchiveStorage.Current.Replace(destPath, tempPath);
        }
        finally
        {
            ArchiveEntries.TryDelete(tempPath, _log);
        }
    }

    //unpacks and packs every entry again: for a rar, or a zip too unusual to copy across as it is
    private void Repack(Stream source, Stream output, byte[] xml, CancellationToken cancel = default)
    {
        using var reader = ReaderFactory.OpenReader(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        while (reader.MoveToNextEntry())
        {
            cancel.ThrowIfCancellationRequested();
            var entry = reader.Entry;
            if (entry.IsDirectory || entry.Key is null)
                continue;

            var key = entry.Key.Replace('\\', '/');
            if (ArchiveEntries.IsComicInfo(key))
                continue;

            //images are already compressed; don't waste time deflating them
            var level = IsImage(key) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
            var newEntry = zip.CreateEntry(key, level);
            using var es = reader.OpenEntryStream();
            using var ns = newEntry.Open();
            es.CopyTo(ns);
        }

        var xmlEntry = zip.CreateEntry(ComicInfoName, CompressionLevel.Optimal);
        using var xs = xmlEntry.Open();
        xs.Write(xml, 0, xml.Length);
    }

    /// <summary>
    /// Writes a new cbz holding everything in <paramref name="sourcePath"/>, with the given ComicInfo.xml.
    /// Both are then read back and compared, and the cbz only appears under its name if every file in it
    /// matches. The source is left alone, and so is anything already at <paramref name="destPath"/>.
    /// </summary>
    public void ConvertToCbz(string sourcePath, string destPath, byte[] xml, CancellationToken cancel = default)
    {
        if (File.Exists(destPath))
            throw new IOException($"{Path.GetFileName(destPath)} already exists");

        var tempPath = ArchiveEntries.TempFor(destPath);
        try
        {
            using (var source = ArchiveStorage.Current.OpenRead(sourcePath))
            using (var output = File.Create(tempPath))
                Repack(source, output, xml, cancel);

            var (before, after) = (Fingerprints(sourcePath, cancel), Fingerprints(tempPath, cancel));
            if (before.Count == 0)
                throw new InvalidDataException("There is nothing in this archive to convert");
            if (!before.SequenceEqual(after))
                throw new InvalidDataException("The new file didn't match the original, so it was discarded");

            File.Move(tempPath, destPath);
        }
        finally
        {
            ArchiveEntries.TryDelete(tempPath, _log);
        }
    }

    //every file in an archive except its ComicInfo.xml, by name, size and checksum
    private static List<(string Key, int Length, uint Crc)> Fingerprints(string path, CancellationToken cancel)
    {
        using var stream = ArchiveStorage.Current.OpenRead(path);
        using var reader = StreamingReader(stream);
        var found = new List<(string Key, int Length, uint Crc)>();
        while (reader.MoveToNextEntry())
        {
            cancel.ThrowIfCancellationRequested();
            if (reader.Entry.IsDirectory || reader.Entry.Key is null || ArchiveEntries.IsComicInfo(reader.Entry.Key))
                continue;
            var bytes = ArchiveEntries.ReadCurrent(reader);
            found.Add((reader.Entry.Key.Replace('\\', '/'), bytes.Length, ZipTailSave.Crc32(bytes)));
        }
        found.Sort();
        return found;
    }

    /// <summary>
    /// Rewrites a cbz without anything its directory doesn't list, such as the ComicInfo.bak an in-place
    /// save can leave behind. The number of bytes that freed.
    /// </summary>
    public long Compact(string path)
    {
        var before = ArchiveStorage.Current.Length(path) ?? 0;
        var xml = Read(path, includeCover: false).ComicInfoXml;
        if (xml is null)
            return 0;
        RebuildCbz(path, path, xml);
        return before - (ArchiveStorage.Current.Length(path) ?? before);
    }

    //same archive: update in place via the tool. otherwise: full extract + repack
    //(needs the real rar tool - 7-Zip can't create rar archives)
    private void SaveAsCbr(string sourcePath, string destPath, byte[] xml)
    {
        if (!ArchiveStorage.CanWriteCbr)
            throw new InvalidOperationException("CBR files can't be written on this device. Save as CBZ instead.");

        var tool = FindRarTool()
            ?? throw new InvalidOperationException(
                "No RAR write tool was found. Set the tool path in Settings, or save as CBZ instead.");

        var samePath = PathComparison.Same(Path.GetFullPath(sourcePath), Path.GetFullPath(destPath));
        var sourceIsRar = SniffFormat(sourcePath) == ArchiveFormat.Cbr;

        var workDir = Path.Combine(Path.GetTempPath(), "cbzLab-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
        try
        {
            var tempArchive = Path.Combine(workDir, "archive.cbr");

            if (samePath && sourceIsRar)
            {
                File.Copy(sourcePath, tempArchive);
                File.WriteAllBytes(Path.Combine(workDir, ComicInfoName), xml);
                RunTool(tool, BuildAddArgs(tempArchive, ComicInfoName), workDir);
            }
            else
            {
                var contentDir = Path.Combine(workDir, "content");
                Directory.CreateDirectory(contentDir);
                ExtractAll(sourcePath, contentDir);
                File.WriteAllBytes(Path.Combine(contentDir, ComicInfoName), xml);
                RunTool(tool, BuildPackArgs(tempArchive), contentDir);
            }

            //checked before anything is replaced, whatever the tool claimed - a tool that reports
            //success while writing some other format must never put a mislabelled file in place
            if (!IsRarFile(tempArchive))
                throw new InvalidOperationException(
                    $"'{Path.GetFileName(tool)}' didn't produce a RAR archive, so nothing was saved. Save as CBZ instead.");

            //the work folder is usually on another drive (or the far side of a network share), where a
            //move is really a copy straight over the original - interrupted, it would leave it truncated.
            //copied beside it first, then swapped in by a rename, which is atomic
            var sibling = ArchiveEntries.TempFor(destPath);
            try
            {
                File.Copy(tempArchive, sibling, overwrite: true);
                ArchiveStorage.Current.Replace(destPath, sibling);
            }
            finally
            {
                ArchiveEntries.TryDelete(sibling, _log);
            }
        }
        finally
        {
            ArchiveEntries.TryDeleteDir(workDir, _log);
        }
    }

    private void ExtractAll(string archivePath, string destDir)
    {
        var root = Path.GetFullPath(destDir + Path.DirectorySeparatorChar);

        using var stream = ArchiveStorage.Current.OpenRead(archivePath);
        using var reader = ReaderFactory.OpenReader(stream);
        while (reader.MoveToNextEntry())
        {
            if (reader.Entry.IsDirectory)
                continue;

            var key = (reader.Entry.Key ?? "").Replace('\\', '/');
            if (Path.GetFileName(key).Length == 0 || ArchiveEntries.IsComicInfo(key))
                continue;

            //anything escaping the extraction root is skipped (zip-slip, GHSA-6c8g-7p36-r338)
            var target = ArchiveEntries.ResolveWithinRoot(root, key, _log);
            if (target is null)
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var es = reader.OpenEntryStream();
            using var fs = File.Create(target);
            es.CopyTo(fs);
        }
    }

    //---------------------------------------------------------------- rar tool

    /// <summary>
    /// The tool CBR saves are written with: the configured path if it's a real RAR writer, else rar on
    /// PATH, else WinRAR's default install folder (where it usually lives, off PATH). 7-Zip is never
    /// accepted: it can't create RAR, and asked to anyway it reports success while writing a 7z-format
    /// archive under the .cbr name - one this app, and most readers, then can't open.
    /// </summary>
    public string? FindRarTool()
    {
        //nothing to run a tool with on android
        if (!ArchiveStorage.CanWriteCbr)
            return null;

        var configured = _settings.Settings.RarToolPath;
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            if (IsRealRar(configured))
                return configured;
            //WinRAR.exe is the gui; its console Rar.exe sits beside it
            var sibling = Path.Combine(Path.GetDirectoryName(configured) ?? "", OperatingSystem.IsWindows() ? "Rar.exe" : "rar");
            if (Path.GetFileNameWithoutExtension(configured).Equals("winrar", StringComparison.OrdinalIgnoreCase) && File.Exists(sibling))
                return sibling;
        }

        if (FindOnPath("rar") is { } onPath)
            return onPath;

        if (OperatingSystem.IsWindows())
        {
            foreach (var root in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            })
            {
                var candidate = Path.Combine(root, "WinRAR", "Rar.exe");
                if (root.Length > 0 && File.Exists(candidate))
                    return candidate;
            }
        }
        return null;
    }

    /// <summary>Why the configured tool path isn't being used, for Settings to show; null when it is (or none is set).</summary>
    public string? ConfiguredToolProblem()
    {
        var configured = _settings.Settings.RarToolPath;
        if (string.IsNullOrWhiteSpace(configured))
            return null;
        if (!File.Exists(configured))
            return "The configured tool wasn't found.";
        if (FindRarTool() == configured)
            return null;
        return $"'{Path.GetFileName(configured)}' can't create RAR archives, so it isn't used - only WinRAR's "
            + "rar tool can (7-Zip reads RAR but writes its own 7z format).";
    }

    private static string? FindOnPath(string exeName)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        var extensions = OperatingSystem.IsWindows() ? new[] { ".exe", ".bat", ".cmd" } : new[] { "" };
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var ext in extensions)
            {
                var full = Path.Combine(dir.Trim(), exeName + ext);
                if (File.Exists(full))
                    return full;
            }
        }
        return null;
    }

    //exactly "rar" - a name merely containing it ("unrar") can extract but not create
    public static bool IsRealRar(string toolPath) =>
        Path.GetFileNameWithoutExtension(toolPath).Equals("rar", StringComparison.OrdinalIgnoreCase);

    //"Rar!" then 0x1A 0x07 opens both RAR4 and RAR5 archives
    public static bool IsRarFile(string path)
    {
        try
        {
            Span<byte> magic = stackalloc byte[6];
            using var fs = File.OpenRead(path);
            return fs.Read(magic) == 6 && magic.SequenceEqual("Rar!\u001a\u0007"u8);
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> BuildAddArgs(string archive, string file) =>
        new[] { "a", "-ep", "-idq", "-y", "--", archive, file };

    private static IEnumerable<string> BuildPackArgs(string archive) =>
        new[] { "a", "-r", "-idq", "-y", "--", archive, "*" };

    //generous: repacking a large book can take a while on a slow disk
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromMinutes(10);

    private static void RunTool(string tool, IEnumerable<string> args, string workingDir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = tool,
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start the archive tool: {tool}");
        //both pipes drained at once: reading one to the end first deadlocks if the tool fills the
        //other's buffer while we wait. a tool that hangs (waiting on a prompt it can't show, say) is
        //stopped rather than leaving the save waiting forever
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(ToolTimeout))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                //it finished just as the time ran out
            }
            throw new InvalidOperationException(
                $"The archive tool didn't finish within {ToolTimeout.TotalMinutes:0} minutes, so it was stopped and nothing was saved.");
        }
        proc.WaitForExit();
        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();

        if (proc.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            throw new InvalidOperationException(
                $"The archive tool reported an error (exit code {proc.ExitCode}).\n" +
                $"{detail.Trim()}\n\n" +
                "Note: only the real 'rar' tool can create RAR archives - 7-Zip can read " +
                "but not write them. Consider saving as CBZ instead.");
        }
    }
}
