using cbzLab.ViewModels;

namespace cbzLab.Services;

/// <summary>Books that look like the same one, the fullest copy first.</summary>
public sealed record DuplicateGroup(string Reason, IReadOnlyList<ComicFileViewModel> Books);

/// <summary>
/// Finds books open more than once: the same pages, whatever the file or its metadata says, or the same
/// series, volume and issue number.
/// </summary>
public static class DuplicateFinder
{
    //signature stands for a book's pages (ArchiveService.PageSignature), null if it can't be had cheaply
    public static List<DuplicateGroup> Find(IReadOnlyList<ComicFileViewModel> files, Func<string, string?> signature,
        Action<int, int, string>? progress = null, CancellationToken cancel = default)
    {
        //only books with equally many pages can match, so the rest are never read
        var candidates = files.Where(f => f.DetectedPageCount > 0)
            .GroupBy(f => f.DetectedPageCount).Where(g => g.Count() > 1).SelectMany(g => g).ToList();
        var signed = new List<(string? Signature, ComicFileViewModel File)>();
        foreach (var file in candidates)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Invoke(signed.Count + 1, candidates.Count, file.FileName);
            signed.Add((signature(file.Path), file));
        }

        var groups = signed.Where(s => s.Signature is not null).GroupBy(s => s.Signature, s => s.File)
            .Where(g => g.Count() > 1).Select(g => Group("Same pages", g)).ToList();

        var samePages = groups.Select(g => g.Books.ToHashSet()).ToList();
        groups.AddRange(files.GroupBy(IssueKey).Where(g => g.Key is not null && g.Count() > 1)
            .Where(g => !samePages.Any(s => s.IsSupersetOf(g)))
            .Select(g => Group("Same series and issue number", g)));

        return groups.OrderBy(g => g.Books[0].FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static DuplicateGroup Group(string reason, IEnumerable<ComicFileViewModel> books) =>
        new(reason, books.OrderByDescending(b => b.DetectedPageCount).ThenByDescending(b => b.FileSize)
            .ThenBy(b => b.Path, StringComparer.OrdinalIgnoreCase).ToList());

    //null without both a series and a number: too little to call two books the same
    private static (string, string, string)? IssueKey(ComicFileViewModel file)
    {
        var series = new string(file.GetValue("Series").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var number = file.GetValue("Number").Trim().ToLowerInvariant();
        if (series.Length == 0 || number.Length == 0)
            return null;
        var trimmed = number.TrimStart('0');
        return (series, file.GetValue("Volume").Trim(), trimmed.Length > 0 && char.IsDigit(trimmed[0]) ? trimmed : "0" + trimmed);
    }
}
