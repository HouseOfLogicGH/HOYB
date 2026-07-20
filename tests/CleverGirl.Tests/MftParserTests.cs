using System.Buffers.Binary;
using System.Text;
using CleverGirl.Core.Mft;

namespace CleverGirl.Tests;

/// <summary>Builds minimal-but-valid FILE records byte by byte.</summary>
internal sealed class RecordBuilder
{
    public const int RecordSize = 1024;
    public const int SectorSize = 512;

    private readonly byte[] _buf = new byte[RecordSize];
    private int _attrOffset = 0x38;

    public RecordBuilder(bool inUse = true, bool isDirectory = false, long baseIndex = 0)
    {
        Encoding.ASCII.GetBytes("FILE").CopyTo(_buf, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(_buf.AsSpan(0x04), 0x30);      // USA offset
        BinaryPrimitives.WriteUInt16LittleEndian(_buf.AsSpan(0x06), 3);         // USA count (1 + 2 sectors)
        BinaryPrimitives.WriteUInt16LittleEndian(_buf.AsSpan(0x10), 1);         // sequence
        BinaryPrimitives.WriteUInt16LittleEndian(_buf.AsSpan(0x14), (ushort)_attrOffset);
        ushort flags = 0;
        if (inUse) flags |= 0x01;
        if (isDirectory) flags |= 0x02;
        BinaryPrimitives.WriteUInt16LittleEndian(_buf.AsSpan(0x16), flags);
        BinaryPrimitives.WriteUInt64LittleEndian(_buf.AsSpan(0x20), (ulong)baseIndex);
    }

    public RecordBuilder AddFileName(long parentIndex, string name, byte ns = 1)
    {
        int contentLen = 0x42 + name.Length * 2;
        int attrLen = Align8(0x18 + contentLen);
        var span = _buf.AsSpan(_attrOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0x30);                    // $FILE_NAME
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)attrLen);
        span[8] = 0;                                                            // resident
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x10..], (uint)contentLen);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x14..], 0x18);           // content offset
        var content = span[0x18..];
        BinaryPrimitives.WriteUInt64LittleEndian(content, (ulong)parentIndex);  // low 48 bits used
        content[0x40] = (byte)name.Length;
        content[0x41] = ns;
        Encoding.Unicode.GetBytes(name).CopyTo(content[0x42..]);
        _attrOffset += attrLen;
        return this;
    }

    public RecordBuilder AddResidentData(int contentLen)
    {
        int attrLen = Align8(0x18 + contentLen);
        var span = _buf.AsSpan(_attrOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0x80);                   // $DATA
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)attrLen);
        span[8] = 0;
        span[9] = 0;                                                            // unnamed
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x10..], (uint)contentLen);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x14..], 0x18);
        _attrOffset += attrLen;
        return this;
    }

    public RecordBuilder AddNonResidentData(long allocatedSize, long lowestVcn = 0)
    {
        int attrLen = 0x48;
        var span = _buf.AsSpan(_attrOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0x80);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)attrLen);
        span[8] = 1;                                                            // non-resident
        span[9] = 0;
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x10..], (ulong)lowestVcn);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x20..], 0x40);           // runlist offset
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x28..], (ulong)allocatedSize);
        _attrOffset += attrLen;
        return this;
    }

    /// <summary>Terminates the attribute list and applies protective fixups.</summary>
    public byte[] Build()
    {
        BinaryPrimitives.WriteUInt32LittleEndian(_buf.AsSpan(_attrOffset), 0xFFFFFFFF);
        // fixups: USA[0] = check value 0xBEEF; stash real sector tails in USA[1..], tails = check
        BinaryPrimitives.WriteUInt16LittleEndian(_buf.AsSpan(0x30), 0xBEEF);
        for (int s = 0; s < 2; s++)
        {
            int tail = (s + 1) * SectorSize - 2;
            ushort real = BinaryPrimitives.ReadUInt16LittleEndian(_buf.AsSpan(tail));
            BinaryPrimitives.WriteUInt16LittleEndian(_buf.AsSpan(0x32 + s * 2), real);
            BinaryPrimitives.WriteUInt16LittleEndian(_buf.AsSpan(tail), 0xBEEF);
        }
        return _buf;
    }

    private static int Align8(int v) => (v + 7) & ~7;
}

public class MftParserTests
{
    private static MftEntry Parse(RecordBuilder rb, long index = 100)
    {
        byte[] record = rb.Build();
        Assert.True(MftParser.ApplyFixups(record, RecordBuilder.SectorSize));
        Assert.True(MftParser.TryParseRecord(record, index, out var entry));
        return entry;
    }

    [Fact]
    public void ApplyFixups_BadCheckValue_Rejected()
    {
        byte[] record = new RecordBuilder().AddFileName(5, "x").Build();
        record[510] = 0x12; // corrupt a sector tail
        Assert.False(MftParser.ApplyFixups(record, RecordBuilder.SectorSize));
    }

    [Fact]
    public void Parse_ResidentFile_NameParentAndSize()
    {
        var entry = Parse(new RecordBuilder().AddFileName(5, "test.txt").AddResidentData(500));
        Assert.Equal(100, entry.Index);
        Assert.True(entry.InUse);
        Assert.False(entry.IsDirectory);
        Assert.Equal(5, entry.ParentIndex);
        Assert.Equal("test.txt", entry.Name);
        Assert.Equal(500, entry.AllocatedSize);
        Assert.Equal(0, entry.BaseIndex);
    }

    [Fact]
    public void Parse_NonResidentData_UsesAllocatedSize()
    {
        var entry = Parse(new RecordBuilder().AddFileName(5, "big.bin").AddNonResidentData(8192));
        Assert.Equal(8192, entry.AllocatedSize);
    }

    [Fact]
    public void Parse_NonResidentExtent_NotFirst_Ignored()
    {
        var entry = Parse(new RecordBuilder().AddFileName(5, "frag.bin").AddNonResidentData(8192, lowestVcn: 16));
        Assert.Equal(0, entry.AllocatedSize);
    }

    [Fact]
    public void Parse_DosOnlyName_Ignored()
    {
        var entry = Parse(new RecordBuilder().AddFileName(5, "LONGNA~1", ns: 2));
        Assert.Null(entry.Name);
    }

    [Fact]
    public void Parse_Directory_FlagSet()
    {
        var entry = Parse(new RecordBuilder(isDirectory: true).AddFileName(5, "folder"));
        Assert.True(entry.IsDirectory);
    }

    [Fact]
    public void Parse_ExtensionRecord_SurfacesBaseIndex()
    {
        var entry = Parse(new RecordBuilder(baseIndex: 42).AddNonResidentData(4096));
        Assert.Equal(42, entry.BaseIndex);
    }

    [Fact]
    public void Parse_NotInUse_Flagged()
    {
        var entry = Parse(new RecordBuilder(inUse: false).AddFileName(5, "gone.txt"));
        Assert.False(entry.InUse);
    }

    [Fact]
    public void ParseRunList_TwoPositiveRuns_AbsoluteLcns()
    {
        // run 1: header 0x21 → 2-byte length, 1-byte offset... build: len=4 (2 bytes), lcn delta 0x1234 (2 bytes) → header 0x22
        byte[] runs = { 0x22, 0x04, 0x00, 0x34, 0x12, 0x21, 0x02, 0x10, 0x00 };
        var list = MftParser.ParseRunList(runs);
        Assert.Equal(2, list.Count);
        Assert.Equal((0x1234, 4L), list[0]);
        Assert.Equal((0x1234 + 0x10, 2L), list[1]);
    }

    [Fact]
    public void ParseRunList_NegativeDelta_SignExtended()
    {
        byte[] runs = { 0x11, 0x04, 0x50, 0x11, 0x02, 0xF0, 0x00 };
        var list = MftParser.ParseRunList(runs);
        Assert.Equal((0x50, 4L), list[0]);
        Assert.Equal((0x50 - 0x10, 2L), list[1]);
    }
}
