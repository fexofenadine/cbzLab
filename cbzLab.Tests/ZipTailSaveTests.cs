using System.IO.Compression;
using System.Text;
using cbzLab.Services;
using SharpCompress.Readers;

namespace cbzLab.Tests;

public class ZipTailSaveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cbzLabTests_tail_" + Guid.NewGuid().ToString("N"));
    private readonly LogService _log;

    public ZipTailSaveTests()
    {
        Directory.CreateDirectory(_dir);
        _log = new LogService(Path.Combine(_dir, "logs"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string Journal => Path.Combine(_dir, "journal");

    private static readonly byte[] NewXml = Encoding.UTF8.GetBytes(
        "<?xml version=\"1.0\"?><ComicInfo><Series>New</Series><Notes>after the save</Notes></ComicInfo>");

    private static byte[] Page(int n) => Enumerable.Range(0, 5000 + n * 37).Select(i => (byte)(i * 7 + n)).ToArray();

    //pages first and ComicInfo.xml (if any) where asked; seekable = false writes data descriptors
    private string MakeBook(string name, string[] order, bool seekable = true, string? comment = null)
    {
        var path = Path.Combine(_dir, name);
        using (var fs = File.Create(path))
        {
            Stream target = seekable ? fs : new NonSeekable(fs);
            using var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
            foreach (var entryName in order)
            {
                var entry = zip.CreateEntry(entryName, entryName.EndsWith(".xml") ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
                using var s = entry.Open();
                if (entryName.EndsWith(".xml"))
                    s.Write(Encoding.UTF8.GetBytes("<ComicInfo><Series>Old</Series></ComicInfo>"));
                else
                    s.Write(Page(int.Parse(Path.GetFileNameWithoutExtension(entryName))));
            }
            if (comment is not null)
                zip.Comment = comment;
        }
        return path;
    }

    private static Dictionary<string, byte[]> ReadAll(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        });
    }

    //the forward-only reader the full save and the cbr path use must read the result too
    private static List<string> ReadWithSharpCompress(string path)
    {
        var names = new List<string>();
        using var s = File.OpenRead(path);
        using var reader = ReaderFactory.OpenReader(s);
        while (reader.MoveToNextEntry())
        {
            if (reader.Entry.IsDirectory)
                continue;
            names.Add(reader.Entry.Key!);
            using var es = reader.OpenEntryStream();
            es.CopyTo(Stream.Null);
        }
        return names;
    }

    private void AssertSavedCorrectly(string path, string[] pages)
    {
        var entries = ReadAll(path);
        Assert.Equal(NewXml, entries["ComicInfo.xml"]);
        foreach (var p in pages)
            Assert.Equal(Page(int.Parse(Path.GetFileNameWithoutExtension(p))), entries[p]);
        Assert.Equal(pages.Length + 1, entries.Count);
        Assert.Equal(pages.Length + 1, ReadWithSharpCompress(path).Count);
    }

    [Fact]
    public void Replaces_a_last_ComicInfo_without_touching_the_pages()
    {
        var pages = new[] { "1.jpg", "2.jpg", "3.jpg" };
        var path = MakeBook("a.cbz", pages.Append("ComicInfo.xml").ToArray());
        var before = File.ReadAllBytes(path);

        Assert.True(ZipTailSave.TrySave(path, NewXml, Journal, _log));

        AssertSavedCorrectly(path, pages);
        //every byte before the old ComicInfo.xml is exactly as it was
        var after = File.ReadAllBytes(path);
        Assert.Equal(before.AsSpan(0, 1000).ToArray(), after.AsSpan(0, 1000).ToArray());
        Assert.Empty(Directory.GetFiles(Journal));
    }

    [Fact]
    public void Adds_ComicInfo_to_a_book_without_one()
    {
        var pages = new[] { "1.jpg", "2.jpg" };
        var path = MakeBook("b.cbz", pages);
        Assert.True(ZipTailSave.TrySave(path, NewXml, Journal, _log));
        AssertSavedCorrectly(path, pages);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Moves_an_earlier_ComicInfo_to_the_end_without_touching_the_pages(bool seekable)
    {
        var pages = new[] { "1.jpg", "2.jpg" };
        var path = MakeBook("c.cbz", new[] { "1.jpg", "sub/ComicInfo.xml", "2.jpg" }, seekable, comment: "kept");
        var length = new FileInfo(path).Length;

        Assert.True(ZipTailSave.TrySave(path, NewXml, Journal, _log));

        var entries = ReadAll(path);
        Assert.Equal(NewXml, entries["ComicInfo.xml"]);
        foreach (var p in pages)
            Assert.Equal(Page(int.Parse(Path.GetFileNameWithoutExtension(p))), entries[p]);
        Assert.Equal(3, entries.Count);
        //a reader that walks the entries finds the old one too, but not as a second ComicInfo.xml
        Assert.Equal(new[] { "1.jpg", "sub/ComicInfo.bak", "2.jpg", "ComicInfo.xml" }, ReadWithSharpCompress(path));

        //the next save replaces the new one, so what's left behind never adds up
        var once = new FileInfo(path).Length;
        Assert.True(ZipTailSave.TrySave(path, NewXml, Journal, _log));
        Assert.Equal(once, new FileInfo(path).Length);
        Assert.InRange(once - length, 0, 1000);
        Assert.Empty(Directory.GetFiles(Journal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recover_undoes_a_save_that_moved_an_earlier_ComicInfo(bool renamed)
    {
        var path = MakeBook("r.cbz", new[] { "ComicInfo.xml", "1.jpg", "2.jpg" });
        var before = File.ReadAllBytes(path);
        ZipTailSave.TailPlan plan;
        using (var s = File.OpenRead(path))
            plan = ZipTailSave.Plan(s, NewXml, DateTime.Now)!;
        Assert.Equal("xml", Encoding.ASCII.GetString(before, (int)plan.OrphanAt, 3));
        ZipTailSave.WriteJournal(path, plan, before[(int)plan.Cut..], Journal, Encoding.ASCII.GetBytes("xml"));
        using (var f = File.OpenWrite(path))
        {
            f.SetLength(plan.Cut);
            f.Position = plan.Cut;
            f.Write(plan.NewTail);
            f.Position = plan.OrphanAt;
            if (renamed)
                f.Write(Encoding.ASCII.GetBytes("bak"));
        }

        Assert.Single(ZipTailSave.Recover(Journal, _log));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_rebuild_copies_pages_as_they_are_and_drops_what_was_left_behind(bool seekable)
    {
        var pages = new[] { "1.jpg", "2.jpg", "3.jpg" };
        var path = MakeBook("s.cbz", new[] { "ComicInfo.xml", "1.jpg", "2.jpg", "3.jpg" }, seekable, comment: "kept");
        Assert.True(ZipTailSave.TrySave(path, Encoding.UTF8.GetBytes("<ComicInfo/>"), Journal, _log));

        using var source = File.OpenRead(path);
        var copy = Path.Combine(_dir, "copy.cbz");
        using (var output = File.Create(copy))
            Assert.True(ZipTailSave.TryRebuild(source, output, NewXml, DateTime.Now));

        AssertSavedCorrectly(copy, pages);
        using var zip = ZipFile.OpenRead(copy);
        Assert.Equal("kept", zip.Comment);
    }

    [Fact]
    public void Refuses_two_ComicInfo_entries()
    {
        var path = MakeBook("d.cbz", new[] { "1.jpg", "extra/ComicInfo.xml", "ComicInfo.xml" });
        var before = File.ReadAllBytes(path);
        Assert.False(ZipTailSave.TrySave(path, NewXml, Journal, _log));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void Refuses_a_zip64_style_offset()
    {
        var path = MakeBook("e.cbz", new[] { "1.jpg", "ComicInfo.xml" });
        var bytes = File.ReadAllBytes(path);
        //central directory offset in the end record set to the zip64 marker
        BitConverter.GetBytes(uint.MaxValue).CopyTo(bytes, bytes.Length - 22 + 16);
        File.WriteAllBytes(path, bytes);
        Assert.False(ZipTailSave.TrySave(path, NewXml, Journal, _log));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void Refuses_something_that_is_not_a_zip()
    {
        var path = Path.Combine(_dir, "f.cbr");
        var bytes = Encoding.ASCII.GetBytes("Rar!\x1A\x07\x00").Concat(new byte[500]).ToArray();
        File.WriteAllBytes(path, bytes);
        Assert.False(ZipTailSave.TrySave(path, NewXml, Journal, _log));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void Keeps_entries_written_with_data_descriptors()
    {
        var pages = new[] { "1.jpg", "2.jpg", "3.jpg" };
        var path = MakeBook("g.cbz", pages.Append("ComicInfo.xml").ToArray(), seekable: false);
        Assert.True(ZipTailSave.TrySave(path, NewXml, Journal, _log));
        AssertSavedCorrectly(path, pages);
    }

    [Fact]
    public void Keeps_the_archive_comment()
    {
        var path = MakeBook("h.cbz", new[] { "1.jpg", "ComicInfo.xml" }, comment: "scanned by someone");
        Assert.True(ZipTailSave.TrySave(path, NewXml, Journal, _log));
        using var zip = ZipFile.OpenRead(path);
        Assert.Equal("scanned by someone", zip.Comment);
    }

    [Fact]
    public void Repeated_saves_do_not_grow_the_file()
    {
        var path = MakeBook("i.cbz", new[] { "1.jpg", "2.jpg", "ComicInfo.xml" });
        Assert.True(ZipTailSave.TrySave(path, NewXml, Journal, _log));
        var size = new FileInfo(path).Length;
        for (var i = 0; i < 5; i++)
            Assert.True(ZipTailSave.TrySave(path, NewXml, Journal, _log));
        Assert.Equal(size, new FileInfo(path).Length);
        AssertSavedCorrectly(path, new[] { "1.jpg", "2.jpg" });
    }

    [Fact]
    public void The_full_save_path_takes_it_for_a_book_saved_onto_itself()
    {
        using var cfg = new TestConfig();
        var archive = new ArchiveService(cfg.Settings, cfg.Schema, cfg.Log);
        var pages = new[] { "1.jpg", "2.jpg" };
        var path = MakeBook("j.cbz", pages.Append("ComicInfo.xml").ToArray());
        archive.Save(path, path, ArchiveFormat.Cbz, NewXml);
        AssertSavedCorrectly(path, pages);
        var read = archive.Read(path);
        Assert.Equal(NewXml, read.ComicInfoXml);
        Assert.Equal(2, read.ImagePageCount);
    }

    //a save that died at each stage: nothing written yet, cut but not written, half the new tail, all of it
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(100)]
    public void Recover_puts_back_a_book_whose_save_died(int percentWritten)
    {
        var path = MakeBook("k.cbz", new[] { "1.jpg", "2.jpg", "ComicInfo.xml" });
        var original = File.ReadAllBytes(path);

        ZipTailSave.TailPlan plan;
        using (var fs = File.OpenRead(path))
            plan = ZipTailSave.Plan(fs, NewXml, DateTime.Now)!;
        var originalTail = original.AsSpan((int)plan.Cut).ToArray();
        ZipTailSave.WriteJournal(path, plan, originalTail, Journal);

        if (percentWritten >= 0)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
            fs.SetLength(plan.Cut);
            fs.Seek(plan.Cut, SeekOrigin.Begin);
            fs.Write(plan.NewTail, 0, plan.NewTail.Length * percentWritten / 100);
        }

        var restored = ZipTailSave.Recover(Journal, _log);

        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(percentWritten >= 0 ? 1 : 0, restored.Count);
        Assert.Empty(Directory.GetFiles(Journal));
    }

    [Fact]
    public void Recover_leaves_alone_a_book_changed_by_something_else_since()
    {
        var path = MakeBook("l.cbz", new[] { "1.jpg", "ComicInfo.xml" });
        ZipTailSave.TailPlan plan;
        using (var fs = File.OpenRead(path))
            plan = ZipTailSave.Plan(fs, NewXml, DateTime.Now)!;
        ZipTailSave.WriteJournal(path, plan, File.ReadAllBytes(path).AsSpan((int)plan.Cut).ToArray(), Journal);

        //another program rewrote the book completely in the meantime
        File.Delete(path);
        var replaced = MakeBook("l.cbz", new[] { "9.jpg", "8.jpg", "7.jpg", "ComicInfo.xml" });
        var theirs = File.ReadAllBytes(replaced);

        Assert.Empty(ZipTailSave.Recover(Journal, _log));
        Assert.Equal(theirs, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(Journal));
    }

    [Fact]
    public void Recover_keeps_the_journal_while_the_book_is_unreachable()
    {
        var path = MakeBook("m.cbz", new[] { "1.jpg", "ComicInfo.xml" });
        ZipTailSave.TailPlan plan;
        using (var fs = File.OpenRead(path))
            plan = ZipTailSave.Plan(fs, NewXml, DateTime.Now)!;
        ZipTailSave.WriteJournal(path, plan, File.ReadAllBytes(path).AsSpan((int)plan.Cut).ToArray(), Journal);
        var moved = path + ".away";
        File.Move(path, moved);

        Assert.Empty(ZipTailSave.Recover(Journal, _log));
        Assert.Single(Directory.GetFiles(Journal));
    }

    [Fact]
    public void Crc32_matches_the_standard_check_value()
    {
        Assert.Equal(0xCBF43926u, ZipTailSave.Crc32("123456789"u8));
    }

    private sealed class NonSeekable(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }
}
