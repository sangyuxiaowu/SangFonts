using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts.Tests;

public sealed partial class FontEditorTests
{
    [Fact]
    public void WritesRevisionCodePagesSelectionAndNameMetadata()
    {
        var source = FontEditor.Create(1000, "Metadata Family", 800, -200).BuildTrueType();
        source = AddNameRecord(
            source, 3, 1, 0x0409, 18, Encoding.BigEndianUnicode.GetBytes("Metadata Family Regular"));
        var editor = FontEditor.From(source);

        editor.SetFontRevision(1.25);
        editor.SetCodePageRanges(0x80000001, 0x00000020);
        editor.SetFontSelectionFlags(0x0020);
        editor.SetVersionString("Version 2.3;SANG");
        editor.RenameSubfamily("SemiBold");

        var afterSubfamilyRename = SfntFont.Read(editor.BuildTrueType().ToArray());
        Assert.Equal("Metadata Family SemiBold",
            FontInfo.Read(afterSubfamilyRename).Names.Records.Single(record => record.NameId == 18).Value);

        editor.RenameFamily("Updated Family");
        foreach (var output in new[] { editor.BuildTrueType(), editor.BuildOpenTypeCff() })
        {
            Assert.Equal(0x00014000, BinaryPrimitives.ReadInt32BigEndian(output.GetTable("head").Span[4..]));

            var os2 = output.GetTable("OS/2").Span;
            Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16BigEndian(os2));
            Assert.Equal((ushort)0x0020, BinaryPrimitives.ReadUInt16BigEndian(os2[62..]));
            Assert.Equal(0x80000001u, BinaryPrimitives.ReadUInt32BigEndian(os2[78..]));
            Assert.Equal(0x00000020u, BinaryPrimitives.ReadUInt32BigEndian(os2[82..]));

            var names = FontInfo.Read(output).Names.Records;
            Assert.Equal("Updated Family", names.Single(record => record.NameId == 1).Value);
            Assert.Equal("SemiBold", names.Single(record => record.NameId == 2).Value);
            Assert.Equal("SemiBold", names.Single(record => record.NameId == 17).Value);
            Assert.Equal("Version 2.3;SANG", names.Single(record => record.NameId == 5).Value);
            Assert.Equal("Updated Family SemiBold", names.Single(record => record.NameId == 18).Value);
        }
    }

    [Fact]
    public void RejectsInvalidRevisionAndMetadataNames()
    {
        var editor = FontEditor.Create(1000, "Metadata Family", 800, -200);

        Assert.Throws<ArgumentOutOfRangeException>(() => editor.SetFontRevision(double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.SetFontRevision(32768));
        Assert.Throws<ArgumentException>(() => editor.SetVersionString("Version\n2.3"));
        Assert.Throws<ArgumentException>(() => editor.RenameSubfamily(" "));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(17)]
    [InlineData(18)]
    public void RefusesSubfamilyRenameWhenARequiredUnicodeNameCannotBeDecoded(ushort nameId)
    {
        var source = FontEditor.Create(1000, "Metadata Family", 800, -200).BuildTrueType();
        source = AddNameRecord(source, 3, 1, 0x0409, nameId, [0xD8, 0x00]);
        var editor = FontEditor.From(source);

        Assert.Throws<NotSupportedException>(() => editor.RenameSubfamily("SemiBold"));
    }
}
