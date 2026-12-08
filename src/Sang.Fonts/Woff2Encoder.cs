using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Sang.Fonts;

/// <summary>Encodes SFNT fonts as WOFF2 using supported table transforms.</summary>
public static partial class Woff2Codec
{
    /// <summary>Encodes an SFNT font as a WOFF2 file.</summary>
    /// <param name="font">The font to encode.</param>
    /// <returns>The complete WOFF2 file.</returns>
    public static byte[] Encode(SfntFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        var validatedFont = SfntFont.Read(font.ToArray()).WithoutTable("DSIG");
        var hasGlyf = validatedFont.TryGetTable("glyf", out _);
        var hasLoca = validatedFont.TryGetTable("loca", out _);
        if (hasGlyf != hasLoca)
        {
            throw new InvalidDataException("A TrueType font must contain both 'glyf' and 'loca' tables.");
        }

        (byte[] Data, uint OriginalGlyfLength, uint OriginalLocaLength)? glyfTransform = null;
        if (hasGlyf)
        {
            var result = Woff2GlyfEncoder.Transform(validatedFont);
            glyfTransform = result;
            var head = validatedFont.GetTable("head").ToArray();
            if (head.Length < 18)
            {
                throw new InvalidDataException("A TrueType font's 'head' table is truncated.");
            }

            var flags = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(16));
            BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(16), (ushort)(flags | (1 << 11)));
            validatedFont = validatedFont.WithTable("head", head);
        }

        var sfntBytes = validatedFont.ToArray();
        validatedFont = SfntFont.Read(sfntBytes);
        var tables = validatedFont.TableTags
            .OrderBy(tag => tag, StringComparer.Ordinal)
            .Select(tag => tag switch
            {
                "glyf" when glyfTransform is not null =>
                    new EncodedTable(tag, glyfTransform.Value.Data, glyfTransform.Value.OriginalGlyfLength, 0),
                "loca" when glyfTransform is not null =>
                    new EncodedTable(tag, ReadOnlyMemory<byte>.Empty, glyfTransform.Value.OriginalLocaLength, 0),
                _ => new EncodedTable(tag, validatedFont.GetTable(tag), (uint)validatedFont.GetTable(tag).Length,
                    tag is "glyf" or "loca" ? 3 : 0)
            })
            .ToArray();

        var uncompressedLength = tables.Aggregate(0, (length, table) => checked(length + table.Data.Length));
        var uncompressed = new byte[uncompressedLength];
        using var directory = new MemoryStream();
        var dataOffset = 0;
        foreach (var table in tables)
        {
            var knownTagIndex = Array.IndexOf(KnownTags, table.Tag);
            directory.WriteByte((byte)((table.TransformVersion << 6) | (knownTagIndex < 0 ? 63 : knownTagIndex)));
            if (knownTagIndex < 0)
            {
                directory.Write(Encoding.ASCII.GetBytes(table.Tag));
            }

            WriteBase128(directory, table.OriginalLength);
            if (table.TransformVersion != 0 || table.Tag is "glyf" or "loca")
            {
                WriteBase128(directory, (uint)table.Data.Length);
            }

            table.Data.Span.CopyTo(uncompressed.AsSpan(dataOffset));
            dataOffset += table.Data.Length;
        }

        var compressed = new byte[BrotliEncoder.GetMaxCompressedLength(uncompressed.Length)];
        if (!BrotliEncoder.TryCompress(uncompressed, compressed, out var compressedLength, quality: 11, window: 24))
        {
            throw new InvalidOperationException("The font tables could not be compressed as a WOFF2 Brotli stream.");
        }

        var directoryBytes = directory.ToArray();
        var fileLength = checked(HeaderLength + directoryBytes.Length + compressedLength);
        var output = new byte[fileLength];
        BinaryPrimitives.WriteUInt32BigEndian(output, Signature);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(4), BinaryPrimitives.ReadUInt32BigEndian(sfntBytes));
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(8), (uint)fileLength);
        BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(12), (ushort)tables.Length);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(16), (uint)sfntBytes.Length);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(20), (uint)compressedLength);
        directoryBytes.CopyTo(output, HeaderLength);
        compressed.AsSpan(0, compressedLength).CopyTo(output.AsSpan(HeaderLength + directoryBytes.Length));
        return output;
    }

    private readonly record struct EncodedTable(
        string Tag,
        ReadOnlyMemory<byte> Data,
        uint OriginalLength,
        int TransformVersion);

    private static void WriteBase128(Stream output, uint value)
    {
        Span<byte> encoded = stackalloc byte[5];
        var position = encoded.Length;
        encoded[--position] = (byte)(value & 0x7F);
        while ((value >>= 7) != 0)
        {
            encoded[--position] = (byte)((value & 0x7F) | 0x80);
        }

        output.Write(encoded[position..]);
    }
}
