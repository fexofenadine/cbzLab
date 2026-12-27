namespace cbzLab.Services;

/// <summary>
/// Waits out a file that is briefly open elsewhere: a cover or page still being read by this app, a virus
/// scanner, an indexer. Blocks, so only for background threads.
/// </summary>
public static class FileRetry
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    public static T WhileInUse<T>(Func<T> open, TimeSpan? patience = null)
    {
        var giveUp = DateTime.UtcNow + (patience ?? Patience);
        while (true)
        {
            try
            {
                return open();
            }
            //the exact type: a missing file or folder is a subclass, and waiting won't bring it back
            catch (IOException ex) when (ex.GetType() == typeof(IOException) && DateTime.UtcNow < giveUp)
            {
                Thread.Sleep(100);
            }
        }
    }
}
