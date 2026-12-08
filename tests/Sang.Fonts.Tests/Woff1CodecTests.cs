using System.Buffers.Binary;

namespace Sang.Fonts.Tests;

public sealed class Woff1CodecTests
{
    [Fact]
    public void DecodesFontToolsWoffWithCompressedAndUncompressedTables()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("base.ttf")));
        var woffData = File.ReadAllBytes(FixturePath("base-ttf.woff"));
        var tableCount = BinaryPrimitives.ReadUInt16BigEndian(woffData.AsSpan(12));
        var compressedLengths = Enumerable.Range(0, tableCount)
            .Select(index => (
                Compressed: BinaryPrimitives.ReadUInt32BigEndian(woffData.AsSpan(44 + index * 20 + 8)),
                Original: BinaryPrimitives.ReadUInt32BigEndian(woffData.AsSpan(44 + index * 20 + 12))))
            .ToArray();

        Assert.Contains(compressedLengths, lengths => lengths.Compressed < lengths.Original);
        Assert.Contains(compressedLengths, lengths => lengths.Compressed == lengths.Original && lengths.Original > 0);

        var decoded = Woff1Codec.Decode(woffData);

        Assert.Equal(source.TableTags.Order(), decoded.TableTags.Order());
        foreach (var tag in source.TableTags.Where(tag => tag != "head"))
        {
            Assert.Equal(source.GetTable(tag).ToArray(), decoded.GetTable(tag).ToArray());
        }

        Assert.True(decoded.GetTable("head").Length >= 54);
    }

    [Fact]
    public void RejectsInvalidTableChecksum()
    {
        var data = File.ReadAllBytes(FixturePath("base-ttf.woff"));
        data[44 + 16] ^= 0x01;

        Assert.Throws<InvalidDataException>(() => Woff1Codec.Decode(data));
    }

    [Fact]
    public void RejectsTableLengthThatTruncatesZlibStream()
    {
        var data = File.ReadAllBytes(FixturePath("base-ttf.woff"));
        var compressedLength = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(44 + 8));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(44 + 8), compressedLength - 1);

        Assert.Throws<InvalidDataException>(() => Woff1Codec.Decode(data));
    }

    [Fact]
    public void EnforcesConfigurableReconstructedSizeBeforeDecompression()
    {
        var data = File.ReadAllBytes(FixturePath("base-ttf.woff"));
        var font = Woff1Codec.Decode(data);
        var size = font.ToArray().Length;
        Assert.Equal(size, Woff1Codec.Decode(data, size).ToArray().Length);
        Assert.Throws<InvalidDataException>(() => Woff1Codec.Decode(data, size - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Woff1Codec.Decode(data, 0));

        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(44 + 12), 500_000_000);
        var error = Assert.Throws<InvalidDataException>(() => Woff1Codec.Decode(data));
        Assert.Contains("size limit", error.Message);
    }

    [Fact]
    public void RejectsOversizedMetadataBeforeDecompression()
    {
        var data = File.ReadAllBytes(FixturePath("base-ttf.woff"));
        var metadataOffset = (data.Length + 3) & ~3;
        Array.Resize(ref data, metadataOffset + 1);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), (uint)data.Length);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(24), (uint)metadataOffset);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(32), 500_000_000);

        var error = Assert.Throws<InvalidDataException>(() => Woff1Codec.Decode(data));

        Assert.Contains("metadata", error.Message);
        Assert.Contains("size limit", error.Message);
    }

    private static string FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", name);
}
