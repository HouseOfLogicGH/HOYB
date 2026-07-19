using System.Buffers.Binary;
using System.Text;

namespace CleverGirl.Core.Mft;

/// <summary>
/// One parsed FILE record. BaseIndex != 0 marks an extension record whose
/// Name/AllocatedSize belong to the base record at that index.
/// </summary>
public readonly record struct MftEntry(
    long Index, bool InUse, bool IsDirectory,
    long ParentIndex, string? Name, long AllocatedSize, long BaseIndex);

/// <summary>Pure parsing of NTFS FILE records and run lists. No I/O.</summary>
public static class MftParser
{
    private const uint AttrFileName = 0x30;
    private const uint AttrData = 0x80;
    private const uint AttrEnd = 0xFFFFFFFF;
    private const byte NamespaceDos = 2;
    private const long FrnIndexMask = 0xFFFFFFFFFFFF; // low 48 bits of a file reference

    /// <summary>
    /// Applies the update sequence array in place. Returns false when the record
    /// is torn (sector tail doesn't match the check value) or not a FILE record.
    /// </summary>
    public static bool ApplyFixups(Span<byte> record, int bytesPerSector)
    {
        if (record.Length < 0x30 || !record[..4].SequenceEqual("FILE"u8)) return false;
        int usaOffset = BinaryPrimitives.ReadUInt16LittleEndian(record[0x04..]);
        int usaCount = BinaryPrimitives.ReadUInt16LittleEndian(record[0x06..]);
        if (usaOffset + usaCount * 2 > record.Length) return false;

        ushort check = BinaryPrimitives.ReadUInt16LittleEndian(record[usaOffset..]);
        for (int i = 1; i < usaCount; i++)
        {
            int tail = i * bytesPerSector - 2;
            if (tail + 2 > record.Length) break;
            if (BinaryPrimitives.ReadUInt16LittleEndian(record[tail..]) != check) return false;
            ushort real = BinaryPrimitives.ReadUInt16LittleEndian(record[(usaOffset + i * 2)..]);
            BinaryPrimitives.WriteUInt16LittleEndian(record[tail..], real);
        }
        return true;
    }

    /// <summary>Parses a fixed-up FILE record. Returns false for records that aren't FILE records.</summary>
    public static bool TryParseRecord(ReadOnlySpan<byte> record, long index, out MftEntry entry)
    {
        entry = default;
        if (record.Length < 0x30 || !record[..4].SequenceEqual("FILE"u8)) return false;

        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(record[0x16..]);
        bool inUse = (flags & 0x01) != 0;
        bool isDir = (flags & 0x02) != 0;
        long baseIndex = (long)(BinaryPrimitives.ReadUInt64LittleEndian(record[0x20..]) & (ulong)FrnIndexMask);

        long parent = 0;
        string? name = null;
        long allocated = 0;

        int offset = BinaryPrimitives.ReadUInt16LittleEndian(record[0x14..]);
        while (offset + 8 <= record.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(record[offset..]);
            if (type == AttrEnd) break;
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(record[(offset + 4)..]);
            if (length <= 0 || offset + length > record.Length) break;
            var attr = record.Slice(offset, length);
            bool nonResident = attr[8] != 0;
            byte attrNameLen = attr[9];

            if (type == AttrFileName && !nonResident)
            {
                int contentOffset = BinaryPrimitives.ReadUInt16LittleEndian(attr[0x14..]);
                var content = attr[contentOffset..];
                byte ns = content[0x41];
                if (ns != NamespaceDos && name is null)
                {
                    int chars = content[0x40];
                    name = Encoding.Unicode.GetString(content.Slice(0x42, chars * 2));
                    parent = (long)(BinaryPrimitives.ReadUInt64LittleEndian(content) & (ulong)FrnIndexMask);
                }
            }
            else if (type == AttrData && attrNameLen == 0)
            {
                if (!nonResident)
                {
                    allocated += BinaryPrimitives.ReadUInt32LittleEndian(attr[0x10..]);
                }
                else if (BinaryPrimitives.ReadUInt64LittleEndian(attr[0x10..]) == 0) // lowest VCN
                {
                    allocated += (long)BinaryPrimitives.ReadUInt64LittleEndian(attr[0x28..]);
                }
            }

            offset += length;
        }

        entry = new MftEntry(index, inUse, isDir, parent, name, allocated, baseIndex);
        return true;
    }

    /// <summary>Decodes a run list into absolute (LCN, cluster count) extents. Sparse runs (offset size 0) are skipped.</summary>
    public static List<(long Lcn, long Clusters)> ParseRunList(ReadOnlySpan<byte> run)
    {
        var extents = new List<(long, long)>();
        long lcn = 0;
        int pos = 0;
        while (pos < run.Length && run[pos] != 0)
        {
            int lengthSize = run[pos] & 0x0F;
            int offsetSize = (run[pos] >> 4) & 0x0F;
            pos++;
            if (pos + lengthSize + offsetSize > run.Length) break;

            long clusters = ReadUnsigned(run.Slice(pos, lengthSize));
            pos += lengthSize;

            if (offsetSize > 0)
            {
                lcn += ReadSigned(run.Slice(pos, offsetSize));
                pos += offsetSize;
                extents.Add((lcn, clusters));
            }
            // offsetSize == 0 → sparse run, no physical clusters
        }
        return extents;
    }

    private static long ReadUnsigned(ReadOnlySpan<byte> bytes)
    {
        long v = 0;
        for (int i = bytes.Length - 1; i >= 0; i--)
            v = (v << 8) | bytes[i];
        return v;
    }

    private static long ReadSigned(ReadOnlySpan<byte> bytes)
    {
        long v = ReadUnsigned(bytes);
        int bits = bytes.Length * 8;
        if (bits < 64 && (v & (1L << (bits - 1))) != 0)
            v -= 1L << bits;
        return v;
    }
}
