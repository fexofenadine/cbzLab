using System.Security.Cryptography;
using System.Text;

namespace cbzLab.Services;

/// <summary>
/// Periodic crash-recovery drafts, one JSON file per unsaved archive. Each running copy of the app keeps
/// its own in ConfigDir/autosave/(session), and holds that folder's session.lock open for as long as it
/// runs, so two copies never offer, or clear, each other's. A folder nobody holds the lock of belongs to
/// a session that ended uncleanly (crash, force-kill, power loss): its drafts are offered back, and stay
/// until each has been restored, declined, or overtaken by a save of that book.
/// </summary>
public class AutosaveService : IDisposable
{
    private const string LockName = "session.lock";

    private readonly string _root;
    private readonly string _dir;
    private readonly LogService _log;
    private readonly FileStream? _lock;

    public AutosaveService(SettingsService settings, LogService log)
    {
        _log = log;
        _root = Path.Combine(settings.ConfigDir, "autosave");
        _dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        try
        {
            _lock = new FileStream(Path.Combine(_dir, LockName), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception ex)
        {
            //drafts still work; another copy started meanwhile could offer them as its own
            _log.Warning($"Could not lock the autosave folder: {ex.Message}");
        }
    }

    //hashed rather than a sanitized filename, since an original path can contain characters
    //no filesystem allows and two different real paths could otherwise collide once sanitized
    private static string FileNameFor(string originalPath) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(PathComparison.Key(originalPath)))) + ".json";

    public void Save(string originalPath, Dictionary<string, string> values) =>
        JsonFileStore.Save(Path.Combine(_dir, FileNameFor(originalPath)), new AutosaveDraft(originalPath, values),
            StoreJson.Default.AutosaveDraft, _log);

    /// <summary>
    /// Drops this book's draft, and any an earlier session left for it. Never throws: it runs right after
    /// a successful save, and a draft locked by a virus scanner or indexer mustn't turn that save into a
    /// reported failure.
    /// </summary>
    public void Clear(string originalPath)
    {
        TryDelete(Path.Combine(_dir, FileNameFor(originalPath)));
        ClearLeftover(originalPath);
    }

    /// <summary>Drops what an earlier session left for this book, once it has been restored or declined.</summary>
    public void ClearLeftover(string originalPath)
    {
        var name = FileNameFor(originalPath);
        foreach (var dir in EndedSessions())
        {
            TryDelete(Path.Combine(dir, name));
            RemoveIfEmpty(dir);
        }
    }

    /// <summary>
    /// Drops this session's own drafts, for a clean exit. Ones left by an earlier session stay: anything
    /// still there couldn't be offered yet (its share was offline, or the book wouldn't open).
    /// </summary>
    public void ClearSession()
    {
        foreach (var file in DraftsIn(_dir))
            TryDelete(file);
    }

    /// <summary>Drafts left by sessions that ended uncleanly, the newest for each book.</summary>
    public List<AutosaveDraft> LoadLeftovers()
    {
        var newest = new Dictionary<string, (DateTime Written, AutosaveDraft Draft)>();
        foreach (var file in EndedSessions().SelectMany(DraftsIn))
        {
            var draft = JsonFileStore.Load<AutosaveDraft?>(file, _log, StoreJson.Default.AutosaveDraft!, () => null);
            if (draft is null)
                continue;
            var key = PathComparison.Key(draft.OriginalPath);
            var written = File.GetLastWriteTimeUtc(file);
            if (!newest.TryGetValue(key, out var seen) || written > seen.Written)
                newest[key] = (written, draft);
        }
        return newest.Values.Select(v => v.Draft).ToList();
    }

    /// <summary>Releases the session, and removes its folder when no drafts are left in it.</summary>
    public void Dispose()
    {
        _lock?.Dispose();
        RemoveIfEmpty(_dir);
        GC.SuppressFinalize(this);
    }

    //the root itself is where versions up to 3.4.0 kept every draft
    private List<string> EndedSessions()
    {
        try
        {
            return Directory.GetDirectories(_root)
                .Where(d => !PathComparison.Same(d, _dir) && !IsRunning(d))
                .Prepend(_root)
                .ToList();
        }
        catch (Exception ex)
        {
            _log.Warning($"Could not look for autosave drafts: {ex.Message}");
            return new List<string>();
        }
    }

    private static bool IsRunning(string sessionDir)
    {
        var lockPath = Path.Combine(sessionDir, LockName);
        if (!File.Exists(lockPath))
            return false;
        try
        {
            using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch
        {
            return true;
        }
    }

    private string[] DraftsIn(string dir)
    {
        try
        {
            return Directory.GetFiles(dir, "*.json");
        }
        catch (Exception ex)
        {
            _log.Warning($"Could not list autosave drafts: {ex.Message}");
            return Array.Empty<string>();
        }
    }

    private void RemoveIfEmpty(string sessionDir)
    {
        try
        {
            if (!PathComparison.Same(sessionDir, _root) && DraftsIn(sessionDir).Length == 0)
                Directory.Delete(sessionDir, recursive: true);
        }
        catch (Exception ex)
        {
            _log.Warning($"Could not remove an old autosave folder: {ex.Message}");
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            _log.Warning($"Could not delete autosave draft '{Path.GetFileName(path)}': {ex.Message}");
        }
    }
}

public record AutosaveDraft(string OriginalPath, Dictionary<string, string> Values);
