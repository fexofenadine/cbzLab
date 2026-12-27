using System.IO.Compression;
using SharpCompress.Readers;
using SkiaSharp;

namespace cbzLab.Services;

/// <summary>Reads a whole book, without changing it, and says what's wrong: damaged, missing or unreadable pages.</summary>
public class ArchiveHealthService
{
    private readonly LogService _log;
    private readonly IEnumerable<string> _imageExtensions;

    public ArchiveHealthService(LogService log, IEnumerable<string> imageExtensions)
    {
        _log = log;
        _imageExtensions = imageExtensions;
    }

    /// <summary>The problems found, empty for a healthy book.</summary>
    public List<string> Check(string path, CancellationToken cancel = default)
    {
        var problems = new List<string>();
        var pages = 0;
        try
        {
            var format = ArchiveService.SniffFormat(path);
            var extension = Path.GetExtension(ArchiveStorage.Current.Name(path)).ToLowerInvariant();
            if (format == ArchiveFormat.Cbr && extension is ".cbz" or ".zip")
                problems.Add($"It is a RAR archive named {extension}, which some readers won't open");
            else if (format == ArchiveFormat.Cbz && extension is ".cbr" or ".rar")
                problems.Add($"It is a ZIP archive named {extension}, which some readers won't open");

            using var stream = ArchiveStorage.Current.OpenRead(path);
            if (format == ArchiveFormat.Cbz)
                CheckZip(stream, problems, ref pages, cancel);
            else
                CheckStreaming(stream, problems, ref pages, cancel);
            if (pages == 0)
                problems.Add("There are no pages in it");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            //a rar is read in one go, so whatever follows the damage couldn't be looked at
            _log.Warning($"Health check of '{path}' stopped: {ex.Message}");
            problems.Add($"It can't be read {(pages == 0 ? "at all" : $"past page {pages}")}: {ex.Message}");
        }
        return problems;
    }

    private void CheckZip(Stream stream, List<string> problems, ref int pages, CancellationToken cancel)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            if (entry.Name.Length == 0)
                continue;
            if (!names.Add(entry.FullName))
                problems.Add($"{entry.FullName}: listed more than once");

            byte[] bytes;
            try
            {
                using var content = entry.Open();
                bytes = ArchiveEntries.ReadAll(content);
                if (ZipTailSave.Crc32(bytes) != entry.Crc32)
                    throw new InvalidDataException("the contents don't match their checksum");
            }
            catch (Exception ex)
            {
                if (IsPage(entry.FullName))
                    pages++;
                problems.Add($"{entry.FullName}: damaged ({ex.Message})");
                continue;
            }
            CheckEntry(entry.FullName, bytes, problems, ref pages);
        }
    }

    private void CheckStreaming(Stream stream, List<string> problems, ref int pages, CancellationToken cancel)
    {
        using var reader = ReaderFactory.OpenReader(stream, new ReaderOptions { LeaveStreamOpen = true });
        while (reader.MoveToNextEntry())
        {
            cancel.ThrowIfCancellationRequested();
            if (!reader.Entry.IsDirectory && reader.Entry.Key is { } key)
                CheckEntry(key, ArchiveEntries.ReadCurrent(reader), problems, ref pages);
        }
    }

    private void CheckEntry(string key, byte[] bytes, List<string> problems, ref int pages)
    {
        if (ArchiveEntries.IsComicInfo(key))
        {
            ComicInfoXml.Parse(bytes, out var unreadable);
            if (unreadable)
                problems.Add($"{key}: not readable as XML");
        }
        else if (IsPage(key))
        {
            pages++;
            if (PageProblem(key, bytes) is { } problem)
                problems.Add($"{key}: {problem}");
        }
    }

    private bool IsPage(string key) => ArchiveEntries.IsImage(key, _imageExtensions) && !ArchiveService.IsJunkEntry(key);

    //decodes the page in full, since one cut short still has a good header
    private static string? PageProblem(string key, byte[] bytes)
    {
        if (bytes.Length == 0)
            return "empty";
        //formats this app has no decoder for can't be judged
        if (Path.GetExtension(key).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp"))
            return null;

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null)
            return "not a readable image";
        using var pixels = new SKBitmap();
        if (!pixels.TryAllocPixels(new SKImageInfo(codec.Info.Width, codec.Info.Height)))
            return null;
        return codec.GetPixels(pixels.Info, pixels.GetPixels()) switch
        {
            SKCodecResult.Success => null,
            SKCodecResult.IncompleteInput => "cut short, so part of the picture is missing",
            _ => "a damaged image",
        };
    }
}
