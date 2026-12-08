using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Sang.Fonts.Tests;

public sealed class CffCharStringsTests
{
    [Fact]
    public void ReadsCharacterStringsFromProjectFont()
    {
        var strings = CffCharStrings.Read(LoadFont());

        Assert.Equal(30, strings.GlyphCount);
        Assert.Equal(".notdef", strings.GetGlyphName(0));
        Assert.Equal("uni0031", strings.GetGlyphName(1));
        Assert.Equal(new byte[] { 248, 236, 14 }, strings.GetCharString(0).ToArray());
        Assert.True(strings.GetCharString(3).Length > 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => strings.GetCharString(strings.GlyphCount));
        Assert.Throws<ArgumentOutOfRangeException>(() => strings.GetGlyphName(strings.GlyphCount));
    }

    [Fact]
    public void ReadsNamesFromCustomCharsetAndCustomStrings()
    {
        var font = SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.otf")));

        var strings = CffCharStrings.Read(font);

        Assert.Equal(104, strings.GlyphCount);
        Assert.Equal(".notdef", strings.GetGlyphName(0));
        Assert.Equal("space", strings.GetGlyphName(1));
        Assert.Equal("uni0021", strings.GetGlyphName(2));
    }

    [Fact]
    public void ReusesDecodedNamesForRepeatedCustomSid()
    {
        var editor = FontEditor.Create(1000, "CFF Name Budget", 800, -200);
        editor.AddGlyph(new GlyphOutline([]), 0, 0);
        editor.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = editor.BuildOpenTypeCff();
        var cff = font.GetTable("CFF ").ToArray();

        var topIndex = SkipIndex(cff, cff[2]);
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(cff.AsSpan(topIndex)));
        Assert.Equal(1, cff[topIndex + 2]);
        var topDict = topIndex + 5;
        Assert.Equal(29, cff[topDict + 21]);
        var charset = BinaryPrimitives.ReadInt32BigEndian(cff.AsSpan(topDict + 22));
        Assert.Equal(0, cff[charset]);
        cff.AsSpan(charset + 1, 2).CopyTo(cff.AsSpan(charset + 3, 2));
        var modified = font.WithTable("CFF ", cff);
        var strings = CffCharStrings.Read(modified);

        var results = new string?[100];
        Parallel.For(0, results.Length, index => results[index] = strings.GetGlyphName(1 + index % 2));
        var first = results[0];
        Assert.Equal("gid00001", first);
        Assert.All(results, result => Assert.Same(first, result));
        Assert.Same(first, strings.GetGlyphName(2));

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 5_000; index++)
        {
            _ = strings.GetGlyphName(2);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 1024, $"Repeated lookups allocated {allocated} bytes.");

        var info = FontInfo.Read(modified);
        Assert.Same(info.Glyphs[1].Name, info.Glyphs[2].Name);
    }

    [Fact]
    public void RepeatedInvalidCustomNameRemainsAnError()
    {
        var editor = FontEditor.Create(1000, "CFF Name", 800, -200);
        editor.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = editor.BuildOpenTypeCff();
        var cff = font.GetTable("CFF ").ToArray();
        var offset = cff.AsSpan().IndexOf("gid00001"u8);
        Assert.True(offset >= 0);
        cff[offset] = 0xff;
        var strings = CffCharStrings.Read(font.WithTable("CFF ", cff));

        Assert.Throws<InvalidDataException>(() => strings.GetGlyphName(1));
        Assert.Throws<InvalidDataException>(() => strings.GetGlyphName(1));
    }

    [Fact]
    public void ReturnedCharStringDoesNotExposeInternalStorage()
    {
        var strings = CffCharStrings.Read(LoadFont());
        var data = strings.GetCharString(0);
        Assert.True(MemoryMarshal.TryGetArray(data, out var array));
        array.Array![array.Offset] = 0;

        Assert.Equal(new byte[] { 248, 236, 14 }, strings.GetCharString(0).ToArray());
    }

    [Fact]
    public void RejectsMalformedCffIndicesAndMismatchedGlyphCounts()
    {
        var font = LoadFont();
        var cff = font.GetTable("CFF ").ToArray();
        cff[4] = 255;
        cff[5] = 255;
        Assert.Throws<InvalidDataException>(() => CffCharStrings.Read(font.WithTable("CFF ", cff)));

        var maxp = font.GetTable("maxp").ToArray();
        maxp[5]--;
        Assert.Throws<InvalidDataException>(() => CffCharStrings.Read(font.WithTable("maxp", maxp)));
    }

    [Fact]
    public void RejectsTrueTypeFonts()
    {
        var font = SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf")));

        Assert.Throws<NotSupportedException>(() => CffCharStrings.Read(font));
    }

    private static SfntFont LoadFont() =>
        SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "fixture-cff.otf")));

    private static int SkipIndex(byte[] data, int offset)
    {
        var count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
        if (count == 0)
        {
            return offset + 2;
        }

        var size = data[offset + 2];
        var lastOffset = 0;
        for (var index = 0; index < size; index++)
        {
            lastOffset = (lastOffset << 8) | data[offset + 3 + count * size + index];
        }

        return offset + 3 + (count + 1) * size + lastOffset - 1;
    }
}
