using System.Buffers.Binary;

namespace Sang.Fonts.Tests;

public sealed class FontStyleMetricsTests
{
    [Theory]
    [InlineData("latin/fixture-cff.otf", 947, -446, 947, 446, 3.0)]
    [InlineData("latin/base.ttf", 860, -260, 880, 280, 2.0)]
    public void ReadsOs2AndPostMetrics(
        string fileName, short ascender, short descender, ushort winAscent, ushort winDescent, double postFormat)
    {
        var font = LoadFont(fileName);

        var os2 = Os2Metrics.Read(font);
        var post = PostMetrics.Read(font);

        Assert.Equal((ushort)3, os2.Version);
        Assert.Equal((ushort)400, os2.WeightClass);
        Assert.Equal((ushort)5, os2.WidthClass);
        Assert.Equal("SANG", os2.VendorId);
        Assert.Equal(ascender, os2.TypographicAscender);
        Assert.Equal(descender, os2.TypographicDescender);
        Assert.Equal(winAscent, os2.WindowsAscent);
        Assert.Equal(winDescent, os2.WindowsDescent);
        Assert.Equal(postFormat, post.Format);
        Assert.Equal(0, post.ItalicAngle);
    }

    [Fact]
    public void ReadsNegativeFractionalPostItalicAngle()
    {
        var font = LoadFont("latin/base.ttf");
        var post = font.GetTable("post").ToArray();
        BinaryPrimitives.WriteInt32BigEndian(post.AsSpan(4), -2 * 65536 - 32768);

        Assert.Equal(-2.5, PostMetrics.Read(font.WithTable("post", post)).ItalicAngle);
    }

    [Theory]
    [InlineData("B&H\0", "B&H")]
    [InlineData("MT\0\0", "MT")]
    [InlineData("\0\0\0\0", "")]
    public void ReadsNullPaddedVendorIds(string raw, string expected)
    {
        var font = LoadFont("latin/base.ttf");
        var os2 = font.GetTable("OS/2").ToArray();
        System.Text.Encoding.ASCII.GetBytes(raw).CopyTo(os2, 58);

        Assert.Equal(expected, Os2Metrics.Read(font.WithTable("OS/2", os2)).VendorId);
    }

    [Fact]
    public void RejectsVendorIdWithNonTrailingNull()
    {
        var font = LoadFont("latin/base.ttf");
        var os2 = font.GetTable("OS/2").ToArray();
        new byte[] { (byte)'A', 0, (byte)'B', 0 }.CopyTo(os2, 58);

        Assert.Throws<InvalidDataException>(() => Os2Metrics.Read(font.WithTable("OS/2", os2)));
    }

    [Fact]
    public void RejectsTruncatedAndUnsupportedOs2Tables()
    {
        var font = LoadFont("latin/fixture-cff.otf");
        var os2 = font.GetTable("OS/2").ToArray();
        Assert.Throws<InvalidDataException>(() => Os2Metrics.Read(font.WithTable("OS/2", os2[..78])));
        BinaryPrimitives.WriteUInt16BigEndian(os2, 6);
        Assert.Throws<NotSupportedException>(() => Os2Metrics.Read(font.WithTable("OS/2", os2)));
        Assert.Throws<InvalidDataException>(() => PostMetrics.Read(font.WithoutTable("post")));
    }

    private static SfntFont LoadFont(string fileName) =>
        SfntFont.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName)));
}
