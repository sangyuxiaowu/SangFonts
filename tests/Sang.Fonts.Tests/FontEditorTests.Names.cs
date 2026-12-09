using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts.Tests;

public sealed partial class FontEditorTests
{
    [Fact]
    public void RenameFamilyUpdatesEveryNameRecordIncludingMacintoshAndUniqueIdentifier()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var editor = FontEditor.From(source);
        editor.RenameFamily("Acceptance Font");

        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var names = FontNames.Read(generated);

        var familyRecords = names.Records.Where(record => record.NameId is 1 or 4).ToArray();
        Assert.NotEmpty(familyRecords);
        Assert.All(familyRecords, record => Assert.Contains("Acceptance", record.Value));
        Assert.All(names.Records.Where(record => record.NameId == 6),
            record => Assert.Equal("AcceptanceFontRegular", record.Value));
        var staleRecords = names.Records.Where(record =>
            record.NameId is 1 or 3 or 4 or 6 &&
            record.Value.Contains("SangHand-Latin", StringComparison.Ordinal)).ToArray();
        Assert.Empty(staleRecords);
    }

    [Fact]
    public void RenameFamilyEncodesMacRomanCharactersBeyondAscii()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var editor = FontEditor.From(source);
        editor.RenameFamily("Café Font");

        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var macRecord = FontNames.Read(generated).Records
            .First(record => record.PlatformId == 1 && record.EncodingId == 0 && record.NameId == 1);
        // é 在 Mac Roman 里是 0x8E，必须编码保存，不能因为不是 ASCII 就丢弃。
        Assert.Equal("Café Font", macRecord.Value);
        var rawRecord = ReadRawNameRecords(generated)
            .First(record => record.PlatformId == 1 && record.EncodingId == 0 && record.NameId == 1);
        Assert.Contains((byte)0x8E, rawRecord.Data);
    }

    [Fact]
    public void RenameFamilyPreservesMacintoshRecordsInOtherEncodings()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var localized = "Test Localized"u8.ToArray();
        // Mac Japanese（平台 1、编码 1）是本地化专用记录：改名不能重写成 Mac Roman，也不能删除。
        var font = AddNameRecord(source, 1, 1, 11, 1, localized);
        var editor = FontEditor.From(font);
        editor.RenameFamily("Acceptance Font");

        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var record = ReadRawNameRecords(generated)
            .Single(record => record.PlatformId == 1 && record.EncodingId == 1 && record.NameId == 1);
        Assert.Equal(localized, record.Data);
    }

    [Fact]
    public void RejectsLineBreakInIdentifierNames()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var brokenPostScriptName = Encoding.BigEndianUnicode.GetBytes("SangHand\r\nLatin");
        var font = AddNameRecord(source, 3, 1, 0x409, 6, brokenPostScriptName);

        Assert.Throws<InvalidDataException>(() => FontEditor.From(font));
    }

    [Fact]
    public void KeepsMultiLineDescriptiveNamesWhenEditing()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var sampleText = Encoding.BigEndianUnicode.GetBytes("第一行\r\n第二行");
        var font = AddNameRecord(source, 3, 1, 0x409, 19, sampleText);

        var editor = FontEditor.From(font);
        var generated = editor.BuildOpenTypeCff();

        var record = ReadRawNameRecords(generated).Single(entry => entry.NameId == 19);
        Assert.Equal(sampleText, record.Data);
        Assert.Empty(FontNames.Read(generated).Issues);
    }

    [Fact]
    public void PreservesUndecodableNameRecordsWhileEditing()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var invalidUnicode = new byte[] { 0xD8, 0x00 };
        var macUndecodable = new byte[] { 0x80, 0x81 };
        var font = AddNameRecord(source, 3, 1, 0x409, 30, invalidUnicode);
        font = AddNameRecord(font, 1, 9, 0, 31, macUndecodable);

        var editor = FontEditor.From(font);
        var generated = editor.BuildOpenTypeCff();
        var records = ReadRawNameRecords(generated);

        Assert.Equal(invalidUnicode, records.Single(record => record.NameId == 30).Data);
        Assert.Equal(macUndecodable, records.Single(record => record.NameId == 31).Data);
        Assert.Equal(2, FontNames.Read(generated).Issues.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreservesFormatOneLanguageTagsAndOpaqueRecords(bool trueType)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var invalidUnicode = new byte[] { 0xD8, 0x00 };
        var unsupportedEncoding = new byte[] { 0x80, 0x81 };
        source = AddNameRecord(source, 3, 1, 0x409, 30, invalidUnicode);
        source = AddNameRecord(source, 1, 9, 0, 31, unsupportedEncoding);
        var font = WithLanguageTags(source, ["en-US", "zh-Hans", "fr"]);
        var editor = FontEditor.From(font);
        editor.RenameFamily("Tagged Font");

        var result = trueType ? editor.BuildTrueType() : editor.BuildOpenTypeCff();
        var generated = SfntFont.Read(result.ToArray());
        var table = generated.GetTable("name").Span;
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(table));
        Assert.Equal(new[] { "en-US", "zh-Hans", "fr" }, ReadLanguageTags(generated));
        var names = FontNames.Read(generated);
        var families = names.Records.Where(record =>
            record.PlatformId == 3 && record.NameId == 1 && record.LanguageId == 0x8000).ToArray();
        Assert.NotEmpty(families);
        Assert.All(families, family =>
        {
            Assert.Equal("Tagged Font", family.Value);
            Assert.Equal("en-US", family.LanguageTag);
        });
        var raw = ReadRawNameRecords(generated);
        var invalid = Assert.Single(raw, record => record.NameId == 30);
        var opaque = Assert.Single(raw, record => record.NameId == 31);
        Assert.Equal((ushort)0x8000, invalid.LanguageId);
        Assert.Equal(invalidUnicode, invalid.Data);
        Assert.Equal((ushort)0x8001, opaque.LanguageId);
        Assert.Equal(unsupportedEncoding, opaque.Data);
        Assert.Equal(2, names.Issues.Count);
    }

    [Fact]
    public void PreservesEmptyFormatOneLanguageTagList()
    {
        var source = FontEditor.Create(1000, "Empty Tags", 800, -200).BuildTrueType();
        var font = WithLanguageTags(source, []);
        var generated = FontEditor.From(font).BuildTrueType();

        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("name").Span));
        Assert.Empty(ReadLanguageTags(generated));
        Assert.Equal(FontNames.Read(font).Records, FontNames.Read(generated).Records);
    }

    private static SfntFont WithLanguageTags(SfntFont font, string[] tags)
    {
        var original = font.GetTable("name").Span;
        var count = BinaryPrimitives.ReadUInt16BigEndian(original[2..]);
        var oldStorage = BinaryPrimitives.ReadUInt16BigEndian(original[4..]);
        var oldStorageLength = original.Length - oldStorage;
        var encoded = tags.Select(Encoding.BigEndianUnicode.GetBytes).ToArray();
        var storage = 6 + count * 12 + 2 + tags.Length * 4;
        var data = new byte[storage + oldStorageLength + encoded.Sum(tag => tag.Length)];
        BinaryPrimitives.WriteUInt16BigEndian(data, 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), count);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), checked((ushort)storage));
        original.Slice(6, count * 12).CopyTo(data.AsSpan(6));
        if (tags.Length > 0)
        {
            for (var index = 0; index < count; index++)
            {
                var record = data.AsSpan(6 + index * 12, 12);
                var platform = BinaryPrimitives.ReadUInt16BigEndian(record);
                var id = BinaryPrimitives.ReadUInt16BigEndian(record[6..]);
                if (platform == 3 && id is 1 or 30)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(record[4..], 0x8000);
                }
                else if (id == 31)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(record[4..], 0x8001);
                }
            }
        }

        var tagRecords = 6 + count * 12;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(tagRecords), checked((ushort)tags.Length));
        original[oldStorage..].CopyTo(data.AsSpan(storage));
        var offset = oldStorageLength;
        for (var index = 0; index < encoded.Length; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(tagRecords + 2 + 4 * index), (ushort)encoded[index].Length);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(tagRecords + 4 + 4 * index), (ushort)offset);
            encoded[index].CopyTo(data, storage + offset);
            offset += encoded[index].Length;
        }

        return font.WithTable("name", data);
    }

    private static string[] ReadLanguageTags(SfntFont font)
    {
        var table = font.GetTable("name").Span;
        var count = BinaryPrimitives.ReadUInt16BigEndian(table[2..]);
        var storage = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
        var tagsOffset = 6 + count * 12;
        var tags = new string[BinaryPrimitives.ReadUInt16BigEndian(table[tagsOffset..])];
        for (var index = 0; index < tags.Length; index++)
        {
            var record = tagsOffset + 2 + index * 4;
            var length = BinaryPrimitives.ReadUInt16BigEndian(table[record..]);
            var offset = BinaryPrimitives.ReadUInt16BigEndian(table[(record + 2)..]);
            tags[index] = Encoding.BigEndianUnicode.GetString(table.Slice(storage + offset, length));
        }

        return tags;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(18)]
    public void RefusesRenameWhenARequiredUnicodeNameCannotBeDecoded(ushort nameId)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var font = AddNameRecord(source, 3, 1, 0x409, nameId, [0xD8, 0x00]);
        var editor = FontEditor.From(font);

        Assert.Throws<NotSupportedException>(() => editor.RenameFamily("New Family"));
    }

    [Fact]
    public void RefusesToRewriteSymbolCmapAsUnicode()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));

        Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.WithTable("cmap", CharacterMapTests.SymbolCmap())));
        Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.WithTable("cmap", CharacterMapTests.UnicodeAndSymbolCmap())));
    }

    private readonly record struct RawNameRecord(
        ushort PlatformId, ushort EncodingId, ushort LanguageId, ushort NameId, byte[] Data);

    private static RawNameRecord[] ReadRawNameRecords(SfntFont font)
    {
        var table = font.GetTable("name").Span;
        var count = BinaryPrimitives.ReadUInt16BigEndian(table[2..]);
        var storage = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
        var records = new RawNameRecord[count];
        for (var index = 0; index < count; index++)
        {
            var offset = 6 + index * 12;
            var length = BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 8)..]);
            var stringOffset = BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 10)..]);
            records[index] = new RawNameRecord(
                BinaryPrimitives.ReadUInt16BigEndian(table[offset..]),
                BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 2)..]),
                BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 4)..]),
                BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 6)..]),
                table.Slice(storage + stringOffset, length).ToArray());
        }

        return records;
    }

    private static SfntFont AddNameRecord(
        SfntFont font, ushort platformId, ushort encodingId, ushort languageId, ushort nameId, byte[] data)
    {
        var table = font.GetTable("name").Span;
        var count = BinaryPrimitives.ReadUInt16BigEndian(table[2..]);
        var storage = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
        var newStorage = 6 + (count + 1) * 12;
        var oldStorageLength = table.Length - storage;
        var result = new byte[newStorage + oldStorageLength + data.Length];
        BinaryPrimitives.WriteUInt16BigEndian(result, 0);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(2), (ushort)(count + 1));
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(4), (ushort)newStorage);
        table.Slice(6, count * 12).CopyTo(result.AsSpan(6));
        var recordOffset = 6 + count * 12;
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset), platformId);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 2), encodingId);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 4), languageId);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 6), nameId);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 8), (ushort)data.Length);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 10), (ushort)oldStorageLength);
        table[storage..].CopyTo(result.AsSpan(newStorage));
        data.CopyTo(result, newStorage + oldStorageLength);
        return font.WithTable("name", result);
    }

}
