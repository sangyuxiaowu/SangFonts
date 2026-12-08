using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Sang.Fonts;

/// <summary>Decodes WOFF2 fonts with null or supported TrueType glyph transforms.</summary>
public static partial class Woff2Codec
{
    /// <summary>Default maximum size in bytes for decompressed tables or the reconstructed SFNT.</summary>
    public const int DefaultMaxDecompressedBytes = 256 * 1024 * 1024;

    private const uint Signature = 0x774F4632;
    private const uint TrueTypeFlavor = 0x00010000;
    private const uint AppleTrueTypeFlavor = 0x74727565;
    private const uint OpenTypeFlavor = 0x4F54544F;
    private const uint CollectionFlavor = 0x74746366;
    private const int HeaderLength = 48;
    private const int MaximumTableCount = 4095;

    private static readonly string[] KnownTags =
    [
        "cmap", "head", "hhea", "hmtx", "maxp", "name", "OS/2", "post",
        "cvt ", "fpgm", "glyf", "loca", "prep", "CFF ", "VORG", "EBDT",
        "EBLC", "gasp", "hdmx", "kern", "LTSH", "PCLT", "VDMX", "vhea",
        "vmtx", "BASE", "GDEF", "GPOS", "GSUB", "EBSC", "JSTF", "MATH",
        "CBDT", "CBLC", "COLR", "CPAL", "SVG ", "sbix", "acnt", "avar",
        "bdat", "bloc", "bsln", "cvar", "fdsc", "feat", "fmtx", "fvar",
        "gvar", "hsty", "just", "lcar", "mort", "morx", "opbd", "prop",
        "trak", "Zapf", "Silf", "Glat", "Gloc", "Feat", "Sill"
    ];

    /// <summary>Decodes a supported WOFF2 font into an SFNT font.</summary>
    /// <param name="data">The complete WOFF2 file.</param>
    /// <returns>The decoded font with validated SFNT table checksums.</returns>
    /// <exception cref="InvalidDataException">The WOFF2 file is malformed.</exception>
    /// <exception cref="NotSupportedException">The font uses a collection or unsupported table transform.</exception>
    public static SfntFont Decode(ReadOnlyMemory<byte> data) => Decode(data, DefaultMaxDecompressedBytes);

    /// <summary>Decodes a WOFF2 font with a caller-specified decompressed size limit.</summary>
    /// <param name="data">The complete WOFF2 file.</param>
    /// <param name="maxDecompressedBytes">Maximum decompressed table stream or reconstructed SFNT size in bytes.</param>
    /// <returns>The decoded font.</returns>
    public static SfntFont Decode(ReadOnlyMemory<byte> data, int maxDecompressedBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDecompressedBytes);
        var bytes = data.Span;
        if (bytes.Length < HeaderLength || ReadUInt32(bytes, 0) != Signature)
        {
            throw new InvalidDataException("The WOFF2 header is missing or invalid.");
        }

        var flavor = ReadUInt32(bytes, 4);
        if (flavor == CollectionFlavor)
        {
            throw new NotSupportedException("WOFF2 collections are not supported.");
        }

        if (flavor is not (TrueTypeFlavor or AppleTrueTypeFlavor or OpenTypeFlavor))
        {
            throw new NotSupportedException($"WOFF2 flavor 0x{flavor:X8} is not supported.");
        }

        if (ReadUInt32(bytes, 8) != bytes.Length)
        {
            throw new InvalidDataException("The WOFF2 file length does not match its header.");
        }

        var tableCount = BinaryPrimitives.ReadUInt16BigEndian(bytes[12..]);
        if (tableCount is 0 or > MaximumTableCount)
        {
            throw new InvalidDataException("The WOFF2 table count is invalid.");
        }

        var compressedLength = ReadLength(ReadUInt32(bytes, 20), "compressed data");
        var entries = new List<TableEntry>(tableCount);
        var tags = new HashSet<string>(StringComparer.Ordinal);
        var position = HeaderLength;
        long uncompressedLength = 0;
        for (var index = 0; index < tableCount; index++)
        {
            Ensure(bytes, position, 1);
            var flags = bytes[position++];
            var tagIndex = flags & 0x3F;
            var transformVersion = flags >> 6;
            string tag;
            if (tagIndex == 63)
            {
                Ensure(bytes, position, 4);
                var tagBytes = bytes.Slice(position, 4);
                position += 4;
                if (!IsValidTag(tagBytes))
                {
                    throw new InvalidDataException("A WOFF2 table tag is invalid.");
                }

                tag = Encoding.ASCII.GetString(tagBytes);
            }
            else
            {
                tag = KnownTags[tagIndex];
            }

            if (!tags.Add(tag))
            {
                throw new InvalidDataException($"The WOFF2 directory contains a duplicate '{tag}' table.");
            }

            var originalLength = ReadBase128(bytes, ref position);
            var isGlyphTable = tag is "glyf" or "loca";
            var isTransformed = isGlyphTable
                ? transformVersion == 0
                : transformVersion != 0;
            var supportedVersion = isGlyphTable
                ? transformVersion is 0 or 3
                : transformVersion == 0;
            if (!supportedVersion)
            {
                _ = ReadBase128(bytes, ref position);
                throw new NotSupportedException($"The WOFF2 '{tag}' transform version {transformVersion} is not supported.");
            }

            var dataLength = isTransformed
                ? ReadBase128(bytes, ref position)
                : originalLength;
            if (tag == "loca" && isTransformed && dataLength != 0)
            {
                throw new InvalidDataException("A transformed WOFF2 'loca' table must have zero transform length.");
            }

            var length = ReadLength(dataLength, $"'{tag}' table");
            uncompressedLength = checked(uncompressedLength + length);
            if (uncompressedLength > maxDecompressedBytes)
            {
                throw new InvalidDataException("The WOFF2 decompressed data exceeds the decompressed size limit.");
            }

            entries.Add(new TableEntry(tag, originalLength, length, transformVersion));
        }

        var compressedOffset = position;
        if (compressedLength > bytes.Length - compressedOffset)
        {
            throw new InvalidDataException("The WOFF2 compressed data is truncated.");
        }

        var compressedEnd = checked(compressedOffset + compressedLength);
        ValidateOptionalBlocks(bytes, compressedEnd);
        var decompressed = DecompressBrotli(
            bytes.Slice(compressedOffset, compressedLength), (int)uncompressedLength);

        var tableData = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var dataOffset = 0;
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            tableData.Add(entry.Tag, decompressed.AsSpan(dataOffset, entry.DataLength).ToArray());
            dataOffset += entry.DataLength;
        }

        if (dataOffset != decompressed.Length)
        {
            throw new InvalidDataException("The WOFF2 directory lengths do not match the decompressed data.");
        }

        ReconstructGlyfAndLoca(entries, tableData, maxDecompressedBytes);
        var sfntLength = 12L + entries.Count * 16 +
            tableData.Values.Sum(data => ((long)data.Length + 3) & ~3L);
        if (sfntLength > maxDecompressedBytes)
        {
            throw new InvalidDataException("The WOFF2 reconstructed SFNT exceeds the decompressed size limit.");
        }

        var tables = entries
            .Select(entry => new FontTable(entry.Tag, tableData[entry.Tag]))
            .ToArray();
        var head = tables.FirstOrDefault(table => table.Tag == "head");
        if (head is null || head.Data.Length < 12)
        {
            throw new InvalidDataException("The WOFF2 font has no complete 'head' table.");
        }

        var kind = flavor == OpenTypeFlavor ? SfntContainerKind.OpenType : SfntContainerKind.TrueType;
        var sfnt = SfntFont.Create(kind, tables).ToArray();
        return SfntFont.Read(sfnt);
    }

    private static void ReconstructGlyfAndLoca(
        List<TableEntry> entries,
        Dictionary<string, byte[]> tableData,
        int maxDecompressedBytes)
    {
        var glyfEntry = entries.FirstOrDefault(entry => entry.Tag == "glyf");
        var locaEntry = entries.FirstOrDefault(entry => entry.Tag == "loca");
        if (glyfEntry is null && locaEntry is null)
        {
            return;
        }

        if (glyfEntry is null || locaEntry is null ||
            (glyfEntry.TransformVersion == 0) != (locaEntry.TransformVersion == 0))
        {
            throw new InvalidDataException("The WOFF2 'glyf' and 'loca' tables must use matching transforms.");
        }

        if (glyfEntry.TransformVersion != 0)
        {
            return;
        }

        if (!tableData.TryGetValue("maxp", out var glyphData) || glyphData.Length < 6 ||
            !tableData.TryGetValue("head", out var headData) || headData.Length < 54 ||
            entries.IndexOf(locaEntry) <= entries.IndexOf(glyfEntry))
        {
            throw new InvalidDataException("The transformed WOFF2 glyph tables are missing required data or order.");
        }

        var glyphCount = BinaryPrimitives.ReadUInt16BigEndian(glyphData.AsSpan(4));
        var otherLength = 12L + entries.Count * 16 +
            tableData.Where(table => table.Key is not ("glyf" or "loca"))
                .Sum(table => ((long)table.Value.Length + 3) & ~3L) +
            (((long)locaEntry.OriginalLength + 3) & ~3L);
        var glyfBudget = maxDecompressedBytes - otherLength;
        if (glyfBudget < 0)
        {
            throw new InvalidDataException("The WOFF2 reconstructed SFNT exceeds the decompressed size limit.");
        }

        var (glyf, loca, indexFormat) = Woff2GlyfDecoder.Decode(
            tableData["glyf"], glyphCount, locaEntry.OriginalLength, (int)glyfBudget);
        var head = headData.ToArray();
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), (short)indexFormat);
        tableData["glyf"] = glyf;
        tableData["loca"] = loca;
        tableData["head"] = head;
    }

    private static byte[] DecompressBrotli(ReadOnlySpan<byte> compressed, int expectedLength)
    {
        var output = new byte[expectedLength];
        using var decoder = new BrotliDecoder();
        var status = decoder.Decompress(compressed, output, out var bytesConsumed, out var bytesWritten);
        if (status != OperationStatus.Done ||
            bytesConsumed != compressed.Length ||
            bytesWritten != expectedLength)
        {
            throw new InvalidDataException("The WOFF2 Brotli stream is invalid or has an unexpected length.");
        }

        return output;
    }

    private static void ValidateOptionalBlocks(ReadOnlySpan<byte> bytes, int compressedEnd)
    {
        var metadataOffset = ReadUInt32(bytes, 28);
        var metadataLength = ReadUInt32(bytes, 32);
        var metadataOriginalLength = ReadUInt32(bytes, 36);
        var privateOffset = ReadUInt32(bytes, 40);
        var privateLength = ReadUInt32(bytes, 44);
        var blocks = new List<(int Offset, int Length)>(2);

        AddOptionalBlock(blocks, metadataOffset, metadataLength, metadataOriginalLength, bytes.Length, "metadata");
        AddOptionalBlock(blocks, privateOffset, privateLength, 0, bytes.Length, "private data");
        blocks.Sort((left, right) => left.Offset.CompareTo(right.Offset));

        var position = compressedEnd;
        foreach (var (offset, length) in blocks)
        {
            if (offset < position || offset > bytes.Length ||
                offset - position > 3 || !bytes[position..offset].IsZeroed())
            {
                throw new InvalidDataException("The WOFF2 optional data blocks overlap or have invalid padding.");
            }

            position = checked(offset + length);
        }

        if (bytes.Length - position > 3 || !bytes[position..].IsZeroed())
        {
            throw new InvalidDataException("The WOFF2 file contains trailing data.");
        }
    }

    private static void AddOptionalBlock(
        List<(int Offset, int Length)> blocks,
        uint offset,
        uint length,
        uint originalLength,
        int fileLength,
        string name)
    {
        if (offset == 0 && length == 0 && originalLength == 0)
        {
            return;
        }

        if (offset == 0 || length == 0 || originalLength == 0 && name == "metadata" ||
            offset > int.MaxValue || length > int.MaxValue || offset % 4 != 0 ||
            offset > fileLength || length > fileLength - offset)
        {
            throw new InvalidDataException($"The WOFF2 {name} block fields are invalid.");
        }

        blocks.Add(((int)offset, (int)length));
    }

    private static uint ReadBase128(ReadOnlySpan<byte> data, ref int position)
    {
        uint value = 0;
        for (var index = 0; index < 5; index++)
        {
            Ensure(data, position, 1);
            var current = data[position++];
            if (index == 0 && current == 0x80 || (value & 0xFE000000) != 0)
            {
                throw new InvalidDataException("A WOFF2 UIntBase128 value is invalid.");
            }

            value = (value << 7) | (uint)(current & 0x7F);
            if ((current & 0x80) == 0)
            {
                return value;
            }
        }

        throw new InvalidDataException("A WOFF2 UIntBase128 value exceeds five bytes.");
    }

    private static int ReadLength(uint value, string name)
    {
        if (value > int.MaxValue)
        {
            throw new InvalidDataException($"The WOFF2 {name} length exceeds the supported size.");
        }

        return (int)value;
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset)
    {
        Ensure(data, offset, 4);
        return BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
    }

    private static void Ensure(ReadOnlySpan<byte> data, int offset, int length)
    {
        if (offset < 0 || length < 0 || offset > data.Length || length > data.Length - offset)
        {
            throw new InvalidDataException("The WOFF2 file is truncated.");
        }
    }

    private static bool IsValidTag(ReadOnlySpan<byte> tag)
    {
        if (tag.Length != 4)
        {
            return false;
        }

        foreach (var value in tag)
        {
            if (value is < 0x20 or > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    private sealed record TableEntry(string Tag, uint OriginalLength, int DataLength, int TransformVersion);
}

internal static class Woff2SpanExtensions
{
    internal static bool IsZeroed(this ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
    }
}
