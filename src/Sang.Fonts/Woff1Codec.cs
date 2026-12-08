using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Sang.Fonts;

/// <summary>Decodes WOFF 1.0 fonts into validated SFNT containers.</summary>
public static class Woff1Codec
{
    /// <summary>Default maximum size in bytes for reconstructed SFNT data or WOFF metadata.</summary>
    public const int DefaultMaxDecompressedBytes = 256 * 1024 * 1024;

    private const uint Signature = 0x774F4646;
    private const uint TrueTypeFlavor = 0x00010000;
    private const uint AppleTrueTypeFlavor = 0x74727565;
    private const uint OpenTypeFlavor = 0x4F54544F;
    private const int HeaderLength = 44;
    private const int TableEntryLength = 20;

    /// <summary>Decodes a WOFF 1.0 file and validates its table checksums and reconstructed SFNT.</summary>
    /// <param name="data">The complete WOFF file.</param>
    /// <returns>The decoded font.</returns>
    /// <exception cref="InvalidDataException">The WOFF file is malformed or has invalid checksums.</exception>
    /// <exception cref="NotSupportedException">The WOFF file contains an unsupported font flavor.</exception>
    public static SfntFont Decode(ReadOnlyMemory<byte> data) => Decode(data, DefaultMaxDecompressedBytes);

    /// <summary>Decodes a WOFF font with a caller-specified decompressed size limit.</summary>
    /// <param name="data">The complete WOFF file.</param>
    /// <param name="maxDecompressedBytes">Maximum reconstructed SFNT or decompressed metadata size in bytes.</param>
    /// <returns>The decoded font.</returns>
    public static SfntFont Decode(ReadOnlyMemory<byte> data, int maxDecompressedBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDecompressedBytes);
        var bytes = data.Span;
        if (bytes.Length < HeaderLength || ReadUInt32(bytes, 0) != Signature)
        {
            throw new InvalidDataException("The WOFF header is missing or invalid.");
        }

        if (ReadUInt32(bytes, 8) != bytes.Length)
        {
            throw new InvalidDataException("The WOFF file length does not match its header.");
        }

        var flavor = ReadUInt32(bytes, 4);
        if (flavor is not (TrueTypeFlavor or AppleTrueTypeFlavor or OpenTypeFlavor))
        {
            throw new NotSupportedException($"WOFF flavor 0x{flavor:X8} is not supported.");
        }

        var tableCount = BinaryPrimitives.ReadUInt16BigEndian(bytes[12..]);
        if (tableCount is 0 or > 4095 ||
            BinaryPrimitives.ReadUInt16BigEndian(bytes[14..]) != 0)
        {
            throw new InvalidDataException("The WOFF table count or reserved field is invalid.");
        }

        var directoryEnd = checked(HeaderLength + tableCount * TableEntryLength);
        if (directoryEnd > bytes.Length)
        {
            throw new InvalidDataException("The WOFF table directory is truncated.");
        }

        var entries = new List<TableEntry>(tableCount);
        var tags = new HashSet<string>(StringComparer.Ordinal);
        var blocks = new List<Block>(tableCount + 2) { new(0, directoryEnd, "header and directory") };
        long reconstructedLength = 12L + tableCount * 16;
        for (var index = 0; index < tableCount; index++)
        {
            var record = bytes.Slice(HeaderLength + index * TableEntryLength, TableEntryLength);
            var tagBytes = record[..4];
            if (!IsValidTag(tagBytes))
            {
                throw new InvalidDataException("A WOFF table tag is invalid.");
            }

            var tag = Encoding.ASCII.GetString(tagBytes);
            if (!tags.Add(tag))
            {
                throw new InvalidDataException($"The WOFF directory contains a duplicate '{tag}' table.");
            }

            var offset = ReadUInt32(record, 4);
            var compressedLength = ReadUInt32(record, 8);
            var originalLength = ReadUInt32(record, 12);
            var checksum = ReadUInt32(record, 16);
            if (offset > int.MaxValue || compressedLength > int.MaxValue ||
                originalLength > int.MaxValue || offset % 4 != 0 || offset < directoryEnd ||
                compressedLength > bytes.Length - offset || compressedLength > originalLength ||
                compressedLength == 0 && originalLength != 0)
            {
                throw new InvalidDataException($"The WOFF '{tag}' table range or length is invalid.");
            }

            reconstructedLength += ((long)originalLength + 3) & ~3L;
            if (reconstructedLength > maxDecompressedBytes)
            {
                throw new InvalidDataException("The WOFF reconstructed SFNT exceeds the decompressed size limit.");
            }

            if (compressedLength != 0)
            {
                blocks.Add(new Block((int)offset, checked((int)(offset + compressedLength)), tag));
            }

            entries.Add(new TableEntry(tag, (int)offset, (int)compressedLength, (int)originalLength, checksum));
        }

        AddOptionalBlocks(bytes, blocks, maxDecompressedBytes);
        ValidateBlocks(bytes, blocks);

        var tables = new FontTable[entries.Count];
        foreach (var (entry, index) in entries.Select((entry, index) => (entry, index)))
        {
            var source = bytes.Slice(entry.Offset, entry.CompressedLength);
            var tableData = entry.CompressedLength == entry.OriginalLength
                ? source.ToArray()
                : DecompressZlib(source, entry.OriginalLength, entry.Tag);
            if (CalculateChecksum(entry.Tag, tableData) != entry.Checksum)
            {
                throw new InvalidDataException($"The WOFF '{entry.Tag}' table checksum is invalid.");
            }

            tables[index] = new FontTable(entry.Tag, tableData);
        }

        var kind = flavor == OpenTypeFlavor ? SfntContainerKind.OpenType : SfntContainerKind.TrueType;
        return SfntFont.Read(SfntFont.Create(kind, tables).ToArray());
    }

    private static void AddOptionalBlocks(ReadOnlySpan<byte> bytes, List<Block> blocks, int maxDecompressedBytes)
    {
        AddOptionalBlock(
            blocks,
            ReadUInt32(bytes, 24),
            ReadUInt32(bytes, 28),
            ReadUInt32(bytes, 32),
            bytes.Length,
            "metadata");
        AddOptionalBlock(
            blocks,
            ReadUInt32(bytes, 36),
            ReadUInt32(bytes, 40),
            0,
            bytes.Length,
            "private data");

        var metadataOffset = ReadUInt32(bytes, 24);
        var metadataLength = ReadUInt32(bytes, 28);
        var metadataOriginalLength = ReadUInt32(bytes, 32);
        if (metadataOffset != 0)
        {
            if (metadataOriginalLength > maxDecompressedBytes)
            {
                throw new InvalidDataException("The WOFF metadata exceeds the decompressed size limit.");
            }

            _ = DecompressZlib(
                bytes.Slice((int)metadataOffset, (int)metadataLength),
                (int)metadataOriginalLength,
                "metadata");
        }
    }

    private static void AddOptionalBlock(
        List<Block> blocks,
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

        if (offset == 0 || length == 0 || name == "metadata" && originalLength == 0 ||
            offset > int.MaxValue || length > int.MaxValue || originalLength > int.MaxValue || offset % 4 != 0 ||
            offset > fileLength || length > fileLength - offset)
        {
            throw new InvalidDataException($"The WOFF {name} block fields are invalid.");
        }

        blocks.Add(new Block((int)offset, checked((int)(offset + length)), name));
    }

    private static void ValidateBlocks(ReadOnlySpan<byte> bytes, List<Block> blocks)
    {
        blocks.Sort((left, right) => left.Start.CompareTo(right.Start));
        var position = 0;
        foreach (var block in blocks)
        {
            if (block.Start < position || block.Start - position > 3 ||
                !IsZeroed(bytes[position..block.Start]))
            {
                throw new InvalidDataException($"The WOFF {block.Name} block overlaps or has invalid padding.");
            }

            position = block.End;
        }

        if (bytes.Length - position > 3 || !IsZeroed(bytes[position..]))
        {
            throw new InvalidDataException("The WOFF file contains trailing data.");
        }
    }

    private static byte[] DecompressZlib(ReadOnlySpan<byte> compressed, int expectedLength, string name)
    {
        using var source = new MemoryStream(compressed.ToArray(), writable: false);
        using var inflater = new ZLibStream(source, CompressionMode.Decompress);
        var output = new byte[expectedLength];
        var offset = 0;
        while (offset < output.Length)
        {
            var bytesRead = inflater.Read(output, offset, output.Length - offset);
            if (bytesRead == 0)
            {
                throw new InvalidDataException($"The WOFF {name} zlib stream is truncated.");
            }

            offset += bytesRead;
        }

        if (inflater.ReadByte() != -1)
        {
            throw new InvalidDataException($"The WOFF {name} zlib stream exceeds its declared length.");
        }

        return output;
    }

    private static uint CalculateChecksum(string tag, ReadOnlySpan<byte> data)
    {
        uint checksum = 0;
        var offset = 0;
        while (data.Length - offset >= sizeof(uint))
        {
            var value = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
            if (tag == "head" && offset == 8)
            {
                value = 0;
            }

            checksum = unchecked(checksum + value);
            offset += sizeof(uint);
        }

        var tailLength = data.Length - offset;
        for (var index = 0; index < tailLength; index++)
        {
            checksum = unchecked(checksum + ((uint)data[offset + index] << ((3 - index) * 8)));
        }

        return checksum;
    }

    private static bool IsValidTag(ReadOnlySpan<byte> tag)
    {
        foreach (var value in tag)
        {
            if (value is < 0x20 or > 0x7E)
            {
                return false;
            }
        }

        return tag.Length == 4;
    }

    private static bool IsZeroed(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    private readonly record struct TableEntry(
        string Tag, int Offset, int CompressedLength, int OriginalLength, uint Checksum);

    private readonly record struct Block(int Start, int End, string Name);
}
