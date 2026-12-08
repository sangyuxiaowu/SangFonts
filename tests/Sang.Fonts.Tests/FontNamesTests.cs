using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts.Tests;

public sealed class FontNamesTests
{
    [Theory]
    [InlineData("latin/fixture-cff.otf", "SangHand Brush")]
    [InlineData("latin/base.ttf", "SangHand-Latin")]
    public void ReadsWindowsFamilyName(string fileName, string expected)
    {
        var names = FontNames.Read(LoadFont(fileName));

        Assert.Contains(names.Records, record =>
            record.NameId == 1 && record.PlatformId == 3 && record.LanguageId == 0x409 &&
            record.Value == expected);
    }

    [Fact]
    public void ReadsChineseNamesWithoutDiscardingLanguage()
    {
        var names = FontNames.Read(LoadFont("latin/base.ttf"));

        Assert.Contains(names.Records, record =>
            record.NameId == 1 && record.LanguageId == 0x804 && record.Value == "桑手写拉丁");
        Assert.Contains(names.Records, record =>
            record.NameId == 2 && record.LanguageId == 0x804 && record.Value == "常规");
    }

    [Fact]
    public void RejectsOutOfBoundsNameStrings()
    {
        var font = LoadFont("latin/base.ttf");
        var name = font.GetTable("name").ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(16), ushort.MaxValue);

        Assert.Throws<InvalidDataException>(() => FontNames.Read(font.WithTable("name", name)));
    }

    [Fact]
    public void BoundsReferencedNameBytesBeforeDecoding()
    {
        const int count = 257;
        const int length = 65534;
        const int storageOffset = 6 + count * 12;
        var table = new byte[storageOffset + length];
        WriteU16(table, 2, count);
        WriteU16(table, 4, storageOffset);
        for (var index = 0; index < count; index++)
        {
            var record = 6 + index * 12;
            WriteU16(table, record, 3);
            WriteU16(table, record + 2, 1);
            WriteU16(table, record + 4, 0x409);
            WriteU16(table, record + 6, 1);
            WriteU16(table, record + 8, length);
        }

        var font = FontWithName(table);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<NotSupportedException>(() => FontNames.Read(font));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 1_000_000, $"Rejected names allocated {allocated} bytes.");

        WriteU16(table, 2, 2);
        var small = FontWithName(table);
        Assert.Equal(2, FontNames.Read(small, length * 2).Records.Count);
        Assert.Throws<NotSupportedException>(() => FontNames.Read(small, length * 2 - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontNames.Read(small, 0));
    }

    [Fact]
    public void ReportsAndSkipsInvalidUnicodeNameString()
    {
        var font = LoadFont("latin/base.ttf");
        var name = font.GetTable("name").ToArray();
        var count = BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(2));
        var record = Enumerable.Range(0, count)
            .Select(index => 6 + index * 12)
            .First(offset => BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(offset)) == 3);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(record + 8), 1);

        var names = FontNames.Read(font.WithTable("name", name));

        var issue = Assert.Single(names.Issues);
        Assert.Equal((record - 6) / 12, issue.RecordIndex);
        Assert.Equal(FontNameIssueKind.InvalidText, issue.Kind);
        Assert.NotEmpty(names.Records);
    }

    [Fact]
    public void ReportsUnavailableMacintoshEncodingWithoutFailingTheFont()
    {
        var table = new byte[19];
        WriteU16(table, 2, 1);
        WriteU16(table, 4, 18);
        WriteU16(table, 6, 1);
        WriteU16(table, 8, 9); // Mac Devanagari has no Windows code page mapping.
        WriteU16(table, 12, 1);
        WriteU16(table, 14, 1);
        table[18] = 0x80;

        var names = FontNames.Read(FontWithName(table));

        Assert.Empty(names.Records);
        var issue = Assert.Single(names.Issues);
        Assert.Equal(0, issue.RecordIndex);
        Assert.Equal(FontNameIssueKind.UnsupportedEncoding, issue.Kind);
    }

    [Theory]
    [InlineData("A1AB", "\u301C")] // Apple maps to WAVE DASH, GBK would give U+FF5E.
    [InlineData("A1AD", "\u22EF")]
    [InlineData("A1E9", "\u00A2")]
    [InlineData("A3A4", "\u00A5")]
    [InlineData("A3FE", "\u203E")]
    [InlineData("A6D9", "\uFF0C\uF87E")] // Undefined in GBK; Apple adds the U+F87E vertical form.
    [InlineData("A6F3", "\u22EF\uF87E")] // Undefined in GBK; Apple adds the U+F87E vertical form.
    [InlineData("A8BC", "\u1E3F")]
    [InlineData("80", "\u00FC\uF87F")] // Apple one-byte addition with its variant marker.
    [InlineData("BABAD2C7D6D0BADA", "汉仪中黑")]
    public void DecodesMacintoshChineseSimplifiedNameRecords(string hex, string expected)
    {
        var bytes = Convert.FromHexString(hex);
        var table = new byte[18 + bytes.Length];
        WriteU16(table, 2, 1);
        WriteU16(table, 4, 18);
        WriteU16(table, 6, 1);
        WriteU16(table, 8, 25);
        WriteU16(table, 10, 0x21);
        WriteU16(table, 12, 1);
        WriteU16(table, 14, (ushort)bytes.Length);
        bytes.CopyTo(table, 18);

        var names = FontNames.Read(FontWithName(table));

        Assert.Equal(expected, Assert.Single(names.Records).Value);
        Assert.Empty(names.Issues);
    }

    [Theory]
    [InlineData("AAA1")] // A1-F7 x A1-FE cell Apple leaves undefined, although GBK decodes it as U+E000.
    [InlineData("AAFE")] // Lead byte 0xAA is undefined across its whole row.
    [InlineData("83")] // C1 control character, kept out of names.
    [InlineData("A1")] // Truncated two-byte sequence.
    [InlineData("A180")] // Invalid trail byte.
    [InlineData("0B")] // Unsupported control character.
    [InlineData("00")] // NUL is not name text.
    public void ReportsInvalidMacintoshChineseSimplifiedBytes(string hex)
    {
        var bytes = Convert.FromHexString(hex);
        var table = new byte[18 + bytes.Length];
        WriteU16(table, 2, 1);
        WriteU16(table, 4, 18);
        WriteU16(table, 6, 1);
        WriteU16(table, 8, 25);
        WriteU16(table, 10, 0x21);
        WriteU16(table, 12, 1);
        WriteU16(table, 14, (ushort)bytes.Length);
        bytes.CopyTo(table, 18);

        var names = FontNames.Read(FontWithName(table));

        Assert.Empty(names.Records);
        Assert.Equal(FontNameIssueKind.InvalidText, Assert.Single(names.Issues).Kind);
    }

    [Fact]
    public void KeepsTabsInMacintoshChineseSimplifiedNameRecords()
    {
        // Real fonts such as Founder's 方正粗黑宋简体 put a tab between vendor and typeface in name ID 3.
        var bytes = Convert.FromHexString("466F756E6465723A09");
        var table = new byte[18 + bytes.Length];
        WriteU16(table, 2, 1);
        WriteU16(table, 4, 18);
        WriteU16(table, 6, 1);
        WriteU16(table, 8, 25);
        WriteU16(table, 10, 0x21);
        WriteU16(table, 12, 3);
        WriteU16(table, 14, (ushort)bytes.Length);
        bytes.CopyTo(table, 18);

        var names = FontNames.Read(FontWithName(table));

        var record = Assert.Single(names.Records);
        Assert.Equal(3, record.NameId);
        Assert.Equal("Founder:\t", record.Value);
        Assert.Empty(names.Issues);
    }

    [Fact]
    public void KeepsLineBreaksInMacintoshChineseSimplifiedNameRecords()
    {
        // Multi-line license and copyright descriptions keep their CR/LF instead of dropping the record.
        var bytes = Convert.FromHexString("436F707972696768740D0A32303236");
        var table = new byte[18 + bytes.Length];
        WriteU16(table, 2, 1);
        WriteU16(table, 4, 18);
        WriteU16(table, 6, 1);
        WriteU16(table, 8, 25);
        WriteU16(table, 10, 0x21);
        WriteU16(table, 12, 13);
        WriteU16(table, 14, (ushort)bytes.Length);
        bytes.CopyTo(table, 18);

        var names = FontNames.Read(FontWithName(table));

        var record = Assert.Single(names.Records);
        Assert.Equal(13, record.NameId);
        Assert.Equal("Copyright\r\n2026", record.Value);
        Assert.Empty(names.Issues);
    }

    [Fact]
    public void ReadsMacintoshRomanNameRecords()
    {
        var table = new byte[19];
        WriteU16(table, 2, 1);
        WriteU16(table, 4, 18);
        WriteU16(table, 6, 1);
        WriteU16(table, 12, 1);
        WriteU16(table, 14, 1);
        table[18] = 0x8E;

        var names = FontNames.Read(FontWithName(table));

        Assert.Equal("é", Assert.Single(names.Records).Value);
    }

    [Fact]
    public void ReadsWindowsShiftJisNameRecords()
    {
        var table = new byte[20];
        WriteU16(table, 2, 1);
        WriteU16(table, 4, 18);
        WriteU16(table, 6, 3);
        WriteU16(table, 8, 2);
        WriteU16(table, 10, 0x411);
        WriteU16(table, 12, 1);
        WriteU16(table, 14, 2);
        table[18] = 0x82;
        table[19] = 0xA0;

        var names = FontNames.Read(FontWithName(table));

        Assert.Equal("あ", Assert.Single(names.Records).Value);
    }

    [Fact]
    public void ReadsLanguageTagsFromNameFormatOne()
    {
        var value = Encoding.BigEndianUnicode.GetBytes("Example");
        var languageTag = Encoding.BigEndianUnicode.GetBytes("en-US");
        var table = new byte[24 + value.Length + languageTag.Length];
        WriteU16(table, 0, 1);
        WriteU16(table, 2, 1);
        WriteU16(table, 4, 24);
        WriteU16(table, 6, 0);
        WriteU16(table, 8, 4);
        WriteU16(table, 10, 0x8000);
        WriteU16(table, 12, 1);
        WriteU16(table, 14, (ushort)value.Length);
        WriteU16(table, 18, 1);
        WriteU16(table, 20, (ushort)languageTag.Length);
        WriteU16(table, 22, (ushort)value.Length);
        value.CopyTo(table, 24);
        languageTag.CopyTo(table, 24 + value.Length);

        var names = FontNames.Read(FontWithName(table));

        var name = Assert.Single(names.Records);
        Assert.Equal("Example", name.Value);
        Assert.Equal((ushort)0x8000, name.LanguageId);
        Assert.Equal("en-US", name.LanguageTag);
    }

    [Fact]
    public void ReferencedStringLimitIncludesLanguageTags()
    {
        var font = FontWithName(FormatOneNameWithLanguageTag());
        Assert.Single(FontNames.Read(font, 12).Records);
        Assert.Throws<NotSupportedException>(() => FontNames.Read(font, 11));
    }

    [Fact]
    public void RejectsMissingLanguageTagReferences()
    {
        var font = FontWithName(FormatOneNameWithLanguageTag());
        var table = font.GetTable("name").ToArray();
        WriteU16(table, 10, 0x8001);

        Assert.Throws<InvalidDataException>(() => FontNames.Read(font.WithTable("name", table)));
    }

    [Fact]
    public void RejectsMissingLanguageTagReferencesEvenForUnsupportedEncodings()
    {
        var font = FontWithName(FormatOneNameWithLanguageTag());
        var table = font.GetTable("name").ToArray();
        WriteU16(table, 6, 1);
        WriteU16(table, 8, 25);
        WriteU16(table, 10, 0x8001);

        Assert.Throws<InvalidDataException>(() => FontNames.Read(font.WithTable("name", table)));
    }

    private static SfntFont LoadFont(string fileName) =>
        SfntFont.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName)));

    private static SfntFont FontWithName(byte[] table) =>
        SfntFont.Create(SfntContainerKind.TrueType, [new FontTable("name", table)]);

    private static byte[] FormatOneNameWithLanguageTag()
    {
        var value = Encoding.BigEndianUnicode.GetBytes("Name");
        var languageTag = Encoding.BigEndianUnicode.GetBytes("fr");
        var table = new byte[24 + value.Length + languageTag.Length];
        WriteU16(table, 0, 1);
        WriteU16(table, 2, 1);
        WriteU16(table, 4, 24);
        WriteU16(table, 6, 0);
        WriteU16(table, 8, 4);
        WriteU16(table, 10, 0x8000);
        WriteU16(table, 12, 1);
        WriteU16(table, 14, (ushort)value.Length);
        WriteU16(table, 18, 1);
        WriteU16(table, 20, (ushort)languageTag.Length);
        WriteU16(table, 22, (ushort)value.Length);
        value.CopyTo(table, 24);
        languageTag.CopyTo(table, 24 + value.Length);
        return table;
    }

    private static void WriteU16(byte[] data, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), value);
}
