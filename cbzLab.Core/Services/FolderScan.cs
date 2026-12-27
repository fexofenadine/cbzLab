namespace cbzLab.Services;

/// <summary>
/// Every comic archive in a folder, natural-sorted by path. A subfolder that can't be read is reported
/// rather than ending the scan, and a link is followed only to somewhere not already scanned, so one that
/// points back up the tree doesn't list the same books over and over.
/// </summary>
public sealed record FolderScan(List<string> Found, List<string> Unreadable)
{
    public static FolderScan Run(string root, bool subfolders = true, Action<int, string>? progress = null,
        CancellationToken cancel = default)
    {
        var found = new List<string>();
        var unreadable = new List<string>();
        var seen = new HashSet<string>(PathComparison.Comparer);
        var pending = new Stack<(string Path, string Real)>();
        pending.Push((root, RealPath(new DirectoryInfo(root), Path.GetFullPath(root))));

        while (pending.TryPop(out var dir))
        {
            cancel.ThrowIfCancellationRequested();
            if (!seen.Add(dir.Real))
                continue;
            progress?.Invoke(found.Count, dir.Path);
            try
            {
                //one listing for both files and folders: over a network share each is a round trip
                foreach (var entry in new DirectoryInfo(dir.Path).EnumerateFileSystemInfos())
                {
                    var path = Path.Combine(dir.Path, entry.Name);
                    if (entry is not DirectoryInfo sub)
                    {
                        if (ArchiveService.IsSupportedArchive(entry.Name))
                            found.Add(path);
                    }
                    else if (subfolders)
                    {
                        pending.Push((path, RealPath(sub, Path.Combine(dir.Real, entry.Name))));
                    }
                }
            }
            catch (Exception)
            {
                unreadable.Add(dir.Path);
            }
        }

        found.Sort(ArchiveService.NaturalCompare);
        return new FolderScan(found, unreadable);
    }

    private static string RealPath(DirectoryInfo dir, string otherwise)
    {
        try
        {
            return dir.LinkTarget is null ? otherwise : dir.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? otherwise;
        }
        catch (Exception)
        {
            //a link that goes nowhere, or in a circle; listing it is what reports it
            return otherwise;
        }
    }
}
