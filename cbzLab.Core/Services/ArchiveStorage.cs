namespace cbzLab.Services;

//where an archive's bytes come from and go to. on the desktop an archive id is a file path; on
//android it is a document uri, which can only be opened as a stream and has no folder to write a
//temp file beside. ArchiveService and the file view model go through this so neither cares which
public interface IArchiveStorage
{
    //true for an id that is an ordinary file path (temp-sibling-then-swap saves work there)
    bool IsFile(string id);

    //a seekable stream over the archive
    Stream OpenRead(string id);

    bool Exists(string id);

    //the file name shown in lists and messages
    string Name(string id);

    long? Length(string id);

    DateTime? Modified(string id);

    //both at once, for storages where each is its own trip to a server
    (long? Length, DateTime? Modified) Stat(string id) => (Length(id), Modified(id));

    //makes the contents of a finished temp file the new contents of the archive; a document has
    //no atomic swap, so an implementation keeps a backup and restores it if the write fails
    void Replace(string id, string tempFile);

    //puts back anything a Replace was killed in the middle of; the names of what was restored
    IReadOnlyList<string> RecoverInterrupted();

    //called with the id of anything a picker returned, so a document's access can be kept for next time
    void Keep(string id);
}

public sealed class FileArchiveStorage : IArchiveStorage
{
    public bool IsFile(string id) => true;

    //a bigger buffer than the default 4 KB: on a network share every refill is a round trip
    public Stream OpenRead(string id) => new FileStream(id, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);

    public bool Exists(string id) => File.Exists(id);

    public string Name(string id) => Path.GetFileName(id);

    public long? Length(string id) => new FileInfo(id).Length;

    public DateTime? Modified(string id) => new FileInfo(id).LastWriteTime;

    public (long? Length, DateTime? Modified) Stat(string id)
    {
        var info = new FileInfo(id);
        return (info.Length, info.LastWriteTime);
    }

    public void Replace(string id, string tempFile) => FileRetry.WhileInUse(() =>
    {
        File.Move(tempFile, id, overwrite: true);
        return true;
    });

    //a rename either happened or didn't
    public IReadOnlyList<string> RecoverInterrupted() => Array.Empty<string>();

    public void Keep(string id)
    {
    }
}

//one storage per app, set once at start-up by the platform head; the desktop never sets it
public static class ArchiveStorage
{
    public static IArchiveStorage Current { get; set; } = new FileArchiveStorage();

    //the id for something a file picker returned: a path for a file, the document uri otherwise
    public static string IdOf(Uri uri)
    {
        var id = LocalPathOf(uri) ?? uri.AbsoluteUri;
        Current.Keep(id);
        return id;
    }

    /// <summary>
    /// The path a uri can be read at, or null if there isn't one. The linux file pickers hand back a share
    /// opened in the file manager as smb://server/share/..., which nothing here can open, but the desktop
    /// also mounts it as an ordinary folder.
    /// </summary>
    public static string? LocalPathOf(Uri uri) => uri.IsFile ? uri.LocalPath
        : uri.Scheme == "smb" && Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime
            ? MountedShare(uri, Path.Combine(runtime, "gvfs"))
        : null;

    //mounts are named "smb-share:server=nas,share=comics", with more after a comma for some
    internal static string? MountedShare(Uri uri, string mounts)
    {
        var parts = Uri.UnescapeDataString(uri.AbsolutePath).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !Directory.Exists(mounts))
            return null;
        var wanted = $"smb-share:server={uri.Host},share={parts[0]}";
        var mount = Directory.GetDirectories(mounts).FirstOrDefault(d =>
            (Path.GetFileName(d) + ",").StartsWith(wanted + ",", StringComparison.OrdinalIgnoreCase));
        return mount is null ? null : Path.Combine(parts.Skip(1).Prepend(mount).ToArray());
    }

    //false on android, where there is no tool to run; the ui hides cbr as a save choice
    public static bool CanWriteCbr => !OperatingSystem.IsAndroid();
}
