using cbzLab.Services;
using cbzLab.ViewModels;

namespace cbzLab.Tests;

public class DiskStampTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "cbzLabTests_stamp_" + Guid.NewGuid().ToString("N") + ".cbz");

    public void Dispose()
    {
        try { File.Delete(_path); } catch { }
    }

    private ComicFileViewModel Open()
    {
        File.WriteAllBytes(_path, new byte[100]);
        var file = new ComicFileViewModel(_path, ArchiveFormat.Cbz, null, new Dictionary<string, string>(), 0);
        file.RecordDiskStamp();
        return file;
    }

    [Fact]
    public void An_untouched_file_is_not_reported()
    {
        Assert.False(Open().ChangedOnDisk());
    }

    [Fact]
    public void A_file_changed_by_something_else_is_reported()
    {
        var file = Open();
        File.WriteAllBytes(_path, new byte[120]);
        Assert.True(file.ChangedOnDisk());
    }

    [Fact]
    public void Same_size_but_a_newer_write_time_is_reported()
    {
        var file = Open();
        File.SetLastWriteTime(_path, DateTime.Now.AddMinutes(5));
        Assert.True(file.ChangedOnDisk());
    }

    [Fact]
    public void Saving_takes_the_new_state_as_the_baseline()
    {
        var file = Open();
        File.WriteAllBytes(_path, new byte[130]);
        file.MarkSaved(Array.Empty<byte>());
        Assert.False(file.ChangedOnDisk());
    }

    [Fact]
    public void Reverting_takes_the_new_state_as_the_baseline()
    {
        var file = Open();
        File.WriteAllBytes(_path, new byte[140]);
        file.ReloadFrom(null, new Dictionary<string, string>(), 0);
        Assert.False(file.ChangedOnDisk());
    }

    [Fact]
    public void A_file_that_was_never_stamped_or_is_gone_is_not_reported()
    {
        File.WriteAllBytes(_path, new byte[10]);
        var unstamped = new ComicFileViewModel(_path, ArchiveFormat.Cbz, null, new Dictionary<string, string>(), 0);
        Assert.False(unstamped.ChangedOnDisk());
        var file = Open();
        File.Delete(_path);
        Assert.False(file.ChangedOnDisk());
    }
}
