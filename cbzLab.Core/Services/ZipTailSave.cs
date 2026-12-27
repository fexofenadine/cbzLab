using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace cbzLab.Services;

/// <summary>
/// The fast save for a CBZ written back onto itself. The new ComicInfo.xml and a new central directory
/// go at the end of the file: over the old ones when ComicInfo.xml was the last entry, as every cbzLab
/// save leaves it, or else after the pages, with the old one dropped from the directory and left behind
/// as an unlisted ComicInfo.bak of a few KB. Either way the pages are never read or rewritten. On a network share that is
/// the difference between moving the whole book twice (once each way) and moving a few kilobytes -
/// measured at 1.3 s against 0.05 s for a 20 MB book on a real NAS.
///
/// It edits the file in place instead of swapping in a finished copy, so before anything is written
/// the bytes being replaced are kept in a local journal. A save that is interrupted (crash, power,
/// a dropped share) leaves the journal behind, and <see cref="Recover"/> puts the book back exactly as
/// it was on the next start - the edit itself is still in the autosave snapshot, which is only cleared
/// once a save returns.
///
/// Anything it doesn't fully understand is refused (null plan) and the caller falls back to the full
/// rebuild: ZIP64, multi-disk, a central directory that isn't directly before the end record, or more
/// than one ComicInfo.xml.
/// </summary>
public static partial class ZipTailSave
{
    private const uint LocalSig = ZipDirectory.LocalSig, CentralSig = ZipDirectory.CentralSig, EndSig = ZipDirectory.EndSig;

    /// <summary>
    /// Where to cut the file and what to write from there. OrphanAt is where the old ComicInfo.xml's
    /// extension sits in its own header when its data stays behind, or -1.
    /// </summary>
    public sealed record TailPlan(long Cut, byte[] NewTail, long OriginalLength, long OrphanAt = -1);

    //what a ComicInfo.xml left behind is renamed to: same length, so only these bytes change
    private static readonly byte[] OrphanExtension = Encoding.ASCII.GetBytes("bak");

    /// <summary>The plan for replacing the archive's ComicInfo.xml with <paramref name="xml"/>; null when the fast path can't be used safely.</summary>
    public static TailPlan? Plan(Stream archive, byte[] xml, DateTime now)
    {
        if (ZipDirectory.Read(archive) is not { } directory)
            return null;

        var kept = directory.Entries.Where(e => !ArchiveEntries.IsComicInfo(e.Name)).ToList();
        if (directory.Entries.Count - kept.Count > 1 || kept.Count + 1 >= ushort.MaxValue)
            return null;

        //by default the new xml goes where the directory was, after everything else
        var cut = directory.Offset;
        long orphanAt = -1;
        if (directory.Entries.Find(e => ArchiveEntries.IsComicInfo(e.Name)) is { } old)
        {
            var header = new byte[30];
            archive.Seek(old.LocalOffset, SeekOrigin.Begin);
            archive.ReadExactly(header);
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LocalSig)
                return null;

            if (kept.All(e => e.LocalOffset < old.LocalOffset))
            {
                //the last entry: nothing else's data comes after it, so it can be cut off
                cut = old.LocalOffset;
            }
            else
            {
                //its data has pages after it, so it stays where it is, out of the directory. readers that
                //walk the entries instead would still find it, so it also stops being called ComicInfo.xml
                var name = new byte[BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26))];
                archive.ReadExactly(name);
                if (!ArchiveEntries.IsComicInfo(Encoding.UTF8.GetString(name)))
                    return null;
                orphanAt = old.LocalOffset + header.Length + name.Length - OrphanExtension.Length;
            }
        }

        var newTail = BuildTail(cut, kept.Select(e => e.Raw).ToList(), xml, directory.Comment, now);
        return cut + newTail.Length >= uint.MaxValue ? null : new TailPlan(cut, newTail, archive.Length, orphanAt);
    }

    /// <summary>
    /// Writes a copy of <paramref name="source"/> with <paramref name="xml"/> as its last entry, moving each
    /// page's compressed bytes across as they are rather than unpacking and packing them again. False, with
    /// nothing written, for an archive <see cref="ZipDirectory"/> won't vouch for. Leaves out folders and
    /// anything not in the directory, such as a ComicInfo.xml an in-place save left behind.
    /// </summary>
    public static bool TryRebuild(Stream source, Stream destination, byte[] xml, DateTime now)
    {
        if (ZipDirectory.Read(source) is not { } directory || directory.Entries.Any(e => e.IsEncrypted)
            || directory.Entries.Count + 1 >= ushort.MaxValue || source.Length + xml.Length + 1024 >= uint.MaxValue)
            return false;

        var entries = directory.Entries
            .Where(e => !ArchiveEntries.IsComicInfo(e.Name) && !e.Name.EndsWith('/') && !e.Name.EndsWith('\\'))
            .ToList();
        //every header is checked before the first byte is written, so a refusal leaves nothing half done
        var headers = new List<byte[]>(entries.Count);
        foreach (var entry in entries)
        {
            var header = new byte[30];
            source.Seek(entry.LocalOffset, SeekOrigin.Begin);
            source.ReadExactly(header);
            var dataAt = entry.LocalOffset + 30L + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26))
                + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28));
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LocalSig || dataAt + entry.CompressedSize > directory.Offset)
                return false;
            headers.Add(header);
        }

        var kept = new List<byte[]>(entries.Count);
        var buffer = new byte[1 << 20];
        long offset = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            var (entry, header, record) = (entries[i], headers[i], (byte[])entries[i].Raw.Clone());

            //the sizes go in the header itself, from the directory, so a trailing data descriptor isn't needed
            var flags = (ushort)(entry.Flags & ~8);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), flags);
            record.AsSpan(16, 12).CopyTo(header.AsSpan(14));
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(8), flags);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(42), (uint)offset);
            UseForwardSlashes(record.AsSpan(46, BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(28))));

            var names = new byte[BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26)) + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28))];
            source.Seek(entry.LocalOffset + 30L, SeekOrigin.Begin);
            source.ReadExactly(names);
            UseForwardSlashes(names.AsSpan(0, BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26))));

            destination.Write(header);
            destination.Write(names);
            for (long left = entry.CompressedSize; left > 0;)
            {
                var part = buffer.AsSpan(0, (int)Math.Min(left, buffer.Length));
                source.ReadExactly(part);
                destination.Write(part);
                left -= part.Length;
            }
            kept.Add(record);
            offset += header.Length + names.Length + entry.CompressedSize;
        }
        destination.Write(BuildTail(offset, kept, xml, directory.Comment, now));
        return true;
    }

    private static void UseForwardSlashes(Span<byte> name) => name.Replace((byte)'\\', (byte)'/');

    private static byte[] BuildTail(long cut, List<byte[]> kept, byte[] xml, byte[] comment, DateTime now)
    {
        byte[] data;
        using (var deflated = new MemoryStream())
        {
            using (var deflate = new DeflateStream(deflated, CompressionLevel.Optimal, leaveOpen: true))
                deflate.Write(xml);
            data = deflated.ToArray();
        }
        var crc = Crc32(xml);
        var name = Encoding.ASCII.GetBytes(ArchiveEntries.ComicInfoName);
        var (dosTime, dosDate) = DosDateTime(now);

        using var output = new MemoryStream();
        var w = new BinaryWriter(output);

        w.Write(LocalSig);
        w.Write((ushort)20);        //version needed: deflate
        w.Write((ushort)0);         //flags
        w.Write((ushort)8);         //deflate
        w.Write(dosTime);
        w.Write(dosDate);
        w.Write(crc);
        w.Write((uint)data.Length);
        w.Write((uint)xml.Length);
        w.Write((ushort)name.Length);
        w.Write((ushort)0);
        w.Write(name);
        w.Write(data);

        var cdStart = cut + output.Length;
        foreach (var record in kept)
            w.Write(record);

        w.Write(CentralSig);
        w.Write((ushort)20);        //version made by
        w.Write((ushort)20);        //version needed
        w.Write((ushort)0);
        w.Write((ushort)8);
        w.Write(dosTime);
        w.Write(dosDate);
        w.Write(crc);
        w.Write((uint)data.Length);
        w.Write((uint)xml.Length);
        w.Write((ushort)name.Length);
        w.Write((ushort)0);         //extra
        w.Write((ushort)0);         //comment
        w.Write((ushort)0);         //disk
        w.Write((ushort)0);         //internal attributes
        w.Write(0u);                //external attributes
        w.Write((uint)cut);         //local header offset
        w.Write(name);

        var cdSize = cut + output.Length - cdStart;
        var entries = (ushort)(kept.Count + 1);
        w.Write(EndSig);
        w.Write((ushort)0);
        w.Write((ushort)0);
        w.Write(entries);
        w.Write(entries);
        w.Write((uint)cdSize);
        w.Write((uint)cdStart);
        w.Write((ushort)comment.Length);
        w.Write(comment);
        w.Flush();
        return output.ToArray();
    }

    private static (ushort Time, ushort Date) DosDateTime(DateTime t)
    {
        if (t.Year < 1980)
            t = new DateTime(1980, 1, 1);
        var time = (ushort)((t.Hour << 11) | (t.Minute << 5) | (t.Second / 2));
        var date = (ushort)(((t.Year - 1980) << 9) | (t.Month << 5) | t.Day);
        return (time, date);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }

    //---------------------------------------------------------------- applying, with the journal

    private sealed record Journal(string Path, long Cut, long OriginalLength, long NewLength, string OriginalTail, string NewTailStart,
        long OrphanAt = -1, string? OrphanOriginal = null);

    /// <summary>
    /// Saves by rewriting only the archive's tail. False (nothing changed) when the fast path doesn't
    /// apply, for the caller to rebuild instead; throws if the write itself fails, after which the
    /// journal left behind restores the book on the next <see cref="Recover"/>.
    /// </summary>
    public static bool TrySave(string path, byte[] xml, string journalDir, LogService log)
    {
        using var file = FileRetry.WhileInUse(() =>
            new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1 << 16));
        var plan = Plan(file, xml, DateTime.Now);
        if (plan is null)
            return false;

        var originalTail = new byte[plan.OriginalLength - plan.Cut];
        file.Seek(plan.Cut, SeekOrigin.Begin);
        file.ReadExactly(originalTail);

        var orphanOriginal = new byte[plan.OrphanAt < 0 ? 0 : OrphanExtension.Length];
        if (plan.OrphanAt >= 0)
        {
            file.Seek(plan.OrphanAt, SeekOrigin.Begin);
            file.ReadExactly(orphanOriginal);
        }

        var journalPath = WriteJournal(path, plan, originalTail, journalDir, orphanOriginal);

        try
        {
            file.SetLength(plan.Cut);
            file.Seek(plan.Cut, SeekOrigin.Begin);
            file.Write(plan.NewTail);
            //after the tail, so a file whose tail is still the old one is known to be untouched
            if (plan.OrphanAt >= 0)
            {
                file.Seek(plan.OrphanAt, SeekOrigin.Begin);
                file.Write(OrphanExtension);
            }
            //all the way to the disk or the server: a share can accept a write and only fail it later, and
            //the journal must still be there if it does
            file.Flush(true);
            file.Dispose();
        }
        catch (Exception writeError)
        {
            //put it straight back while the handle may still work; if it can't, the journal does it next start
            try
            {
                PutBack(file, plan.Cut, originalTail, plan.OrphanAt, orphanOriginal);
                file.Flush(true);
                file.Dispose();
                File.Delete(journalPath);
            }
            catch (Exception restoreError)
            {
                log.Error($"Couldn't restore '{path}' after a failed save; it will be restored on the next start", restoreError);
            }
            throw new IOException($"Saving '{Path.GetFileName(path)}' failed: {writeError.Message}", writeError);
        }

        File.Delete(journalPath);
        log.Info($"Saved '{Path.GetFileName(path)}' by rewriting its last {plan.NewTail.Length} bytes");
        return true;
    }

    private static void PutBack(FileStream file, long cut, byte[] originalTail, long orphanAt, byte[] orphanOriginal)
    {
        if (orphanAt >= 0 && orphanOriginal.Length > 0)
        {
            file.Seek(orphanAt, SeekOrigin.Begin);
            file.Write(orphanOriginal);
        }
        file.SetLength(cut);
        file.Seek(cut, SeekOrigin.Begin);
        file.Write(originalTail);
    }

    //the bytes about to be replaced, on local disk and flushed to it, so they outlive whatever happens to
    //the write that follows. internal so the tests can stage a save that died part-way
    internal static string WriteJournal(string path, TailPlan plan, byte[] originalTail, string journalDir,
        byte[]? orphanOriginal = null)
    {
        Directory.CreateDirectory(journalDir);
        var journalPath = Path.Combine(journalDir, Guid.NewGuid().ToString("N") + ".json");
        var journal = new Journal(Path.GetFullPath(path), plan.Cut, plan.OriginalLength, plan.Cut + plan.NewTail.Length,
            Convert.ToBase64String(originalTail), Convert.ToBase64String(plan.NewTail.AsSpan(0, Math.Min(64, plan.NewTail.Length))),
            plan.OrphanAt, Convert.ToBase64String(orphanOriginal ?? Array.Empty<byte>()));
        using var js = new FileStream(journalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
        JsonSerializer.Serialize(js, journal, JournalJson.Default.Journal);
        js.Flush(true);
        return journalPath;
    }

    /// <summary>
    /// Puts back any book whose fast save was interrupted, from the journals left behind. A book that no
    /// longer looks like either side of that save (changed by something else since) is left alone. A
    /// book that can't be reached right now (a share that's offline) keeps its journal for next time.
    /// </summary>
    public static IReadOnlyList<string> Recover(string journalDir, LogService log)
    {
        var restored = new List<string>();
        if (!Directory.Exists(journalDir))
            return restored;

        foreach (var journalPath in Directory.GetFiles(journalDir, "*.json"))
        {
            Journal? journal;
            try
            {
                journal = JsonSerializer.Deserialize(File.ReadAllText(journalPath), JournalJson.Default.Journal);
            }
            catch (Exception ex)
            {
                log.Warning($"Unreadable save journal '{journalPath}' removed: {ex.Message}");
                TryDelete(journalPath);
                continue;
            }
            if (journal is null)
            {
                TryDelete(journalPath);
                continue;
            }
            if (!File.Exists(journal.Path))
            {
                log.Warning($"Interrupted save of '{journal.Path}' can't be checked yet: the file isn't reachable");
                continue;
            }

            try
            {
                var originalTail = Convert.FromBase64String(journal.OriginalTail);
                var newTailStart = Convert.FromBase64String(journal.NewTailStart);
                using (var file = new FileStream(journal.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var length = file.Length;
                    var atCut = new byte[(int)Math.Min(Math.Max(0, length - journal.Cut), Math.Max(originalTail.Length, newTailStart.Length))];
                    if (length >= journal.Cut)
                    {
                        file.Seek(journal.Cut, SeekOrigin.Begin);
                        file.ReadExactly(atCut);
                    }

                    var untouched = length == journal.OriginalLength && atCut.AsSpan().StartsWith(originalTail);
                    var ours = length >= journal.Cut && length <= Math.Max(journal.NewLength, journal.OriginalLength)
                               && newTailStart.AsSpan().StartsWith(atCut.AsSpan(0, Math.Min(atCut.Length, newTailStart.Length)));
                    if (untouched)
                    {
                        log.Info($"Interrupted save of '{journal.Path}' never changed it");
                    }
                    else if (ours)
                    {
                        PutBack(file, journal.Cut, originalTail, journal.OrphanAt,
                            Convert.FromBase64String(journal.OrphanOriginal ?? ""));
                        file.Flush(true);
                        restored.Add(journal.Path);
                        log.Warning($"Restored '{journal.Path}' after an interrupted save");
                    }
                    else
                    {
                        log.Warning($"Interrupted save of '{journal.Path}' not undone: the file has changed since");
                    }
                }
                TryDelete(journalPath);
            }
            catch (Exception ex)
            {
                //kept, to try again next time
                log.Error($"Couldn't check the interrupted save of '{journal.Path}'", ex);
            }
        }
        return restored;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            //a journal that can't be deleted is checked again next time, and recognised as done
        }
    }

    [System.Text.Json.Serialization.JsonSerializable(typeof(Journal))]
    private partial class JournalJson : System.Text.Json.Serialization.JsonSerializerContext
    {
    }
}
