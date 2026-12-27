using System.Buffers.Binary;
using System.Text;

namespace cbzLab.Services;

/// <summary>One entry of a zip's central directory: its raw record, and what's needed to find its data.</summary>
internal sealed record ZipRecord(byte[] Raw, string Name, ushort Flags, uint CompressedSize, uint LocalOffset)
{
    //an encrypted entry's check byte depends on its flags, so its headers can't be tidied
    public bool IsEncrypted => (Flags & 1) != 0;
}

/// <summary>
/// The central directory of a plain zip, for the saves that work on the archive's own bytes instead of
/// unpacking it. <see cref="Read"/> gives null for anything out of the ordinary (ZIP64, multi-disk, a
/// directory that isn't directly before the end record), and the caller falls back to a full rebuild.
/// </summary>
internal sealed record ZipDirectory(List<ZipRecord> Entries, long Offset, byte[] Comment)
{
    public const uint LocalSig = 0x04034b50, CentralSig = 0x02014b50, EndSig = 0x06054b50, Zip64LocatorSig = 0x07064b50;
    private const int EndRecordSize = 22, MaxEndSearch = EndRecordSize + ushort.MaxValue;

    public static ZipDirectory? Read(Stream archive)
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

        var entries = new List<ZipRecord>(entriesTotal);
        var pos = 0;
        for (var n = 0; n < entriesTotal; n++)
        {
            if (pos + 46 > cd.Length || BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(pos)) != CentralSig)
                return null;
            var r = cd.AsSpan(pos);
            var compressed = BinaryPrimitives.ReadUInt32LittleEndian(r[20..]);
            var uncompressed = BinaryPrimitives.ReadUInt32LittleEndian(r[24..]);
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(r[28..]);
            var recordLength = 46 + nameLength + BinaryPrimitives.ReadUInt16LittleEndian(r[30..])
                + BinaryPrimitives.ReadUInt16LittleEndian(r[32..]);
            var startDisk = BinaryPrimitives.ReadUInt16LittleEndian(r[34..]);
            var localOffset = BinaryPrimitives.ReadUInt32LittleEndian(r[42..]);
            if (pos + recordLength > cd.Length || startDisk != 0 || localOffset >= cdOffset
                || compressed == uint.MaxValue || uncompressed == uint.MaxValue)
                return null;

            entries.Add(new ZipRecord(cd[pos..(pos + recordLength)], Encoding.UTF8.GetString(cd, pos + 46, nameLength),
                BinaryPrimitives.ReadUInt16LittleEndian(r[8..]), compressed, localOffset));
            pos += recordLength;
        }
        return pos == cd.Length
            ? new ZipDirectory(entries, cdOffset, end.AsSpan(endAt + EndRecordSize).ToArray())
            : null;
    }
}
