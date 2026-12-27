using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace cbzLab.Services;

/// <summary>
/// The fast save for a CBZ written back onto itself. Every cbzLab save leaves ComicInfo.xml as the
/// archive's last entry, so a later save can cut the file at that entry and write only the new xml
/// and a new central directory: the pages are never read or rewritten. On a network share that is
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
/// rebuild: ZIP64, multi-disk, a central directory that isn't directly before the end record, more than
/// one ComicInfo.xml, or one that isn't the last entry.
/// </summary>
public static partial class ZipTailSave
{
    private const uint LocalSig = 0x04034b50, CentralSig = 0x02014b50, EndSig = 0x06054b50, Zip64LocatorSig = 0x07064b50;
    private const int EndRecordSize = 22, MaxEndSearch = EndRecordSize + ushort.MaxValue;

    /// <summary>Where to cut the file and what to write from there.</summary>
    public sealed record TailPlan(long Cut, byte[] NewTail, long OriginalLength);

    /// <summary>The plan for replacing the archive's ComicInfo.xml with <paramref name="xml"/>; null when the fast path can't be used safely.</summary>
    public static TailPlan? Plan(Stream archive, byte[] xml, DateTime now)
    {
        var length = archive.Length;
        if (length < EndRecordSize)
            return null;

        var searchLength = (int)Math.Min(length, MaxEndSearch);
        var end = new byte[searchLength];
        archive.Seek(length - searchLength, SeekOrigin.Begin);
        archive.ReadExactly(end);

        //the end record, found by its signature with a comment length that reaches exactly to the end
        var endAt = -1;
        for (var i = searchLength - EndRecordSize; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(i)) == EndSig
                && i + EndRecordSize + BinaryPrimitives.ReadUInt16LittleEndian(end.AsSpan(i + 20)) == searchLength)
            {
                endAt = i;
                break;
            }
        }
        if (endAt < 0)
            return null;

        var e = end.AsSpan(endAt);
        var thisDisk = BinaryPrimitives.ReadUInt16LittleEndian(e[4..]);
        var cdDisk = BinaryPrimitives.ReadUInt16LittleEndian(e[6..]);
        var entriesHere = BinaryPrimitives.ReadUInt16LittleEndian(e[8..]);
        var entriesTotal = BinaryPrimitives.ReadUInt16LittleEndian(e[10..]);
        long cdSize = BinaryPrimitives.ReadUInt32LittleEndian(e[12..]);
        long cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(e[16..]);
        var comment = end.AsSpan(endAt + EndRecordSize).ToArray();
        var endOffset = length - searchLength + endAt;

        if (thisDisk != 0 || cdDisk != 0 || entriesHere != entriesTotal
            || entriesTotal == ushort.MaxValue || cdSize == uint.MaxValue || cdOffset == uint.MaxValue)
            return null;
        //a zip64 locator sits directly before the end record
        if (endAt >= 20 && BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(endAt - 20)) == Zip64LocatorSig)
            return null;
        if (cdOffset + cdSize != endOffset)
            return null;

        var cd = new byte[cdSize];
        archive.Seek(cdOffset, SeekOrigin.Begin);
        archive.ReadExactly(cd);

        var kept = new List<byte[]>();
        long comicInfoOffset = -1, lastOffset = -1;
        var comicInfoCount = 0;
        var pos = 0;
        for (var n = 0; n < entriesTotal; n++)
        {
            if (pos + 46 > cd.Length || BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(pos)) != CentralSig)
                return null;
            var r = cd.AsSpan(pos);
            var compressed = BinaryPrimitives.ReadUInt32LittleEndian(r[20..]);
            var uncompressed = BinaryPrimitives.ReadUInt32LittleEndian(r[24..]);
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(r[28..]);
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(r[30..]);
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(r[32..]);
            var startDisk = BinaryPrimitives.ReadUInt16LittleEndian(r[34..]);
            long localOffset = BinaryPrimitives.ReadUInt32LittleEndian(r[42..]);
            var recordLength = 46 + nameLength + extraLength + commentLength;
            if (pos + recordLength > cd.Length || startDisk != 0
                || compressed == uint.MaxValue || uncompressed == uint.MaxValue || localOffset == uint.MaxValue)
                return null;

            var name = Encoding.UTF8.GetString(cd, pos + 46, nameLength);
            lastOffset = Math.Max(lastOffset, localOffset);
            if (ArchiveEntries.IsComicInfo(name))
            {
                comicInfoCount++;
                comicInfoOffset = localOffset;
            }
            else
            {
                kept.Add(cd[pos..(pos + recordLength)]);
            }
            pos += recordLength;
        }
        if (pos != cd.Length || comicInfoCount > 1)
            return null;

        long cut;
        if (comicInfoCount == 1)
        {
            //only safe to cut there when nothing else's data comes after it
            if (comicInfoOffset != lastOffset)
                return null;
            var local = new byte[4];
            archive.Seek(comicInfoOffset, SeekOrigin.Begin);
            archive.ReadExactly(local);
            if (BinaryPrimitives.ReadUInt32LittleEndian(local) != LocalSig)
                return null;
            cut = comicInfoOffset;
        }
        else
        {
            cut = cdOffset;
        }

        if (kept.Count + 1 >= ushort.MaxValue)
            return null;

        var newTail = BuildTail(cut, kept, xml, comment, now);
        if (cut + newTail.Length >= uint.MaxValue)
            return null;
        return new TailPlan(cut, newTail, length);
    }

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

    private sealed record Journal(string Path, long Cut, long OriginalLength, long NewLength, string OriginalTail, string NewTailStart);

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

        var journalPath = WriteJournal(path, plan, originalTail, journalDir);

        try
        {
            file.SetLength(plan.Cut);
            file.Seek(plan.Cut, SeekOrigin.Begin);
            file.Write(plan.NewTail);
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
                file.SetLength(plan.Cut);
                file.Seek(plan.Cut, SeekOrigin.Begin);
                file.Write(originalTail);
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

    //the bytes about to be replaced, on local disk and flushed to it, so they outlive whatever happens to
    //the write that follows. internal so the tests can stage a save that died part-way
    internal static string WriteJournal(string path, TailPlan plan, byte[] originalTail, string journalDir)
    {
        Directory.CreateDirectory(journalDir);
        var journalPath = Path.Combine(journalDir, Guid.NewGuid().ToString("N") + ".json");
        var journal = new Journal(Path.GetFullPath(path), plan.Cut, plan.OriginalLength, plan.Cut + plan.NewTail.Length,
            Convert.ToBase64String(originalTail), Convert.ToBase64String(plan.NewTail.AsSpan(0, Math.Min(64, plan.NewTail.Length))));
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
                        file.SetLength(journal.Cut);
                        file.Seek(journal.Cut, SeekOrigin.Begin);
                        file.Write(originalTail);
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
