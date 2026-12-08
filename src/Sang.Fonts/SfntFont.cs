using System.Buffers;
using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Sang.Fonts;

/// <summary>Identifies the SFNT scaler signature used by the font.</summary>
public enum SfntContainerKind
{
    /// <summary>A TrueType SFNT container, including the legacy Apple signature.</summary>
    TrueType,
    /// <summary>An OpenType container with the <c>OTTO</c> signature.</summary>
    OpenType
}

/// <summary>Identifies the outline table format present in a font.</summary>
public enum GlyphOutlineKind
{
    /// <summary>No recognized outline table was found.</summary>
    Unknown,
    /// <summary>Outlines are stored in the <c>glyf</c> table.</summary>
    TrueType,
    /// <summary>Outlines are stored in the CFF 1 table.</summary>
    Cff,
    /// <summary>Outlines are stored in the CFF 2 table.</summary>
    Cff2
}

/// <summary>Controls validation of recoverable SFNT directory metadata.</summary>
public enum SfntValidationLevel
{
    /// <summary>Require the directory search fields to match the table count.</summary>
    Strict,
    /// <summary>Ignore directory search fields; structural and checksum validation remains enabled.</summary>
    Compatible
}

/// <summary>A raw SFNT table supplied when creating a font.</summary>
/// <param name="Tag">The four-character table tag.</param>
/// <param name="Data">The bytes stored in the table.</param>
public sealed record FontTable(string Tag, ReadOnlyMemory<byte> Data);

/// <summary>Reads, inspects, and writes the table container of a TrueType or OpenType font.</summary>
public sealed class SfntFont
{
    private const uint TrueTypeScaler = 0x00010000;
    private const uint AppleTrueTypeScaler = 0x74727565;
    private const uint OpenTypeScaler = 0x4F54544F;
    private const uint CollectionTag = 0x74746366;
    private const uint ChecksumMagic = 0xB1B0AFBA;
    private const int MaximumTableCount = 4095;
    private const int MaximumCollectionFonts = 4096;
    private const int CollectionChecksumBlockSize = 1024;
    private const string HeadTag = "head";

    private readonly uint _scalerType;
    private readonly ReadOnlyDictionary<string, ReadOnlyByteMemoryManager> _tables;

    private SfntFont(uint scalerType, Dictionary<string, ReadOnlyByteMemoryManager> tables)
    {
        _scalerType = scalerType;
        _tables = new ReadOnlyDictionary<string, ReadOnlyByteMemoryManager>(tables);
        ContainerKind = scalerType == OpenTypeScaler
            ? SfntContainerKind.OpenType
            : SfntContainerKind.TrueType;
        OutlineKind = GetOutlineKind(tables);
    }

    /// <summary>Gets the SFNT container kind.</summary>
    public SfntContainerKind ContainerKind { get; }

    /// <summary>Gets the detected outline table format.</summary>
    public GlyphOutlineKind OutlineKind { get; }

    /// <summary>Gets the tags of all tables in this font.</summary>
    public IReadOnlyCollection<string> TableTags => _tables.Keys;

    /// <summary>Reads an SFNT font from a readable stream.</summary>
    /// <param name="source">The stream containing the font bytes.</param>
    /// <returns>The parsed SFNT table container.</returns>
    /// <exception cref="InvalidDataException">The input is malformed, has invalid checksums, or uses an unsupported signature.</exception>
    public static SfntFont Read(Stream source) => Read(source, SfntValidationLevel.Compatible);

    /// <summary>Reads an SFNT font from a stream with the specified validation level.</summary>
    /// <param name="source">The stream containing the font bytes.</param>
    /// <param name="validationLevel">The directory metadata validation level.</param>
    /// <returns>The parsed SFNT table container.</returns>
    public static SfntFont Read(Stream source, SfntValidationLevel validationLevel)
    {
        ValidateLevel(validationLevel);
        return Read(ReadAll(source), validationLevel);
    }

    /// <summary>Reads an SFNT stream with a caller-specified input size limit.</summary>
    /// <param name="source">The stream containing the font bytes.</param>
    /// <param name="validationLevel">The directory metadata validation level.</param>
    /// <param name="maxInputBytes">The maximum number of input bytes.</param>
    /// <returns>The parsed SFNT table container.</returns>
    /// <exception cref="InvalidDataException">The input exceeds the limit or is malformed.</exception>
    public static SfntFont Read(Stream source, SfntValidationLevel validationLevel, int maxInputBytes)
    {
        ValidateLevel(validationLevel);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInputBytes);
        return Read(ReadAll(source, maxInputBytes), validationLevel);
    }

    /// <summary>Reads an SFNT font from memory.</summary>
    /// <param name="data">The font bytes.</param>
    /// <returns>The parsed SFNT table container.</returns>
    /// <exception cref="InvalidDataException">The input is malformed, has invalid checksums, or uses an unsupported signature.</exception>
    public static SfntFont Read(ReadOnlyMemory<byte> data) => Read(data, SfntValidationLevel.Compatible);

    /// <summary>Reads an SFNT font from memory with the specified validation level.</summary>
    /// <param name="data">The font bytes.</param>
    /// <param name="validationLevel">The directory metadata validation level.</param>
    /// <returns>The parsed SFNT table container.</returns>
    public static SfntFont Read(ReadOnlyMemory<byte> data, SfntValidationLevel validationLevel)
    {
        ValidateLevel(validationLevel);
        if (data.Length >= 4 && BinaryPrimitives.ReadUInt32BigEndian(data.Span) == CollectionTag)
        {
            throw new InvalidDataException("The font is a collection; use ReadCollection to select its faces.");
        }

        return ReadFace(data, 0, null, validationLevel);
    }

    /// <summary>Reads a standalone font or every face in a TrueType Collection.</summary>
    /// <param name="data">The font or collection bytes.</param>
    /// <returns>The font faces in collection order.</returns>
    /// <exception cref="InvalidDataException">The input collection or any contained face is malformed.</exception>
    public static IReadOnlyList<SfntFont> ReadCollection(ReadOnlyMemory<byte> data) =>
        ReadCollection(data, SfntValidationLevel.Compatible);

    /// <summary>Reads a font or collection with the specified validation level.</summary>
    /// <param name="data">The font or collection bytes.</param>
    /// <param name="validationLevel">The directory metadata validation level.</param>
    /// <returns>The font faces in collection order.</returns>
    public static IReadOnlyList<SfntFont> ReadCollection(
        ReadOnlyMemory<byte> data, SfntValidationLevel validationLevel)
    {
        ValidateLevel(validationLevel);
        if (data.Length < 4 || BinaryPrimitives.ReadUInt32BigEndian(data.Span) != CollectionTag)
        {
            return Array.AsReadOnly(new[] { Read(data, validationLevel) });
        }

        var snapshot = data.ToArray();
        var bytes = snapshot.AsSpan();
        if (bytes.Length < 12)
        {
            throw new InvalidDataException("The TTC header is truncated.");
        }

        var version = BinaryPrimitives.ReadUInt32BigEndian(bytes[4..]);
        if (version is not (0x00010000 or 0x00020000))
        {
            throw new NotSupportedException($"TTC version 0x{version:X8} is not supported.");
        }

        var fontCount = BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]);
        if (fontCount is 0 or > MaximumCollectionFonts)
        {
            throw new InvalidDataException("The TTC font count is invalid.");
        }

        var offsetsLength = checked((int)fontCount * 4);
        var headerLength = checked(12 + offsetsLength + (version == 0x00020000 ? 12 : 0));
        if (bytes.Length < headerLength)
        {
            throw new InvalidDataException("The TTC font offset array or version 2 signature fields are truncated.");
        }

        var protectedRanges = new List<(int Start, int End)> { (0, headerLength) };
        var directoryOffsets = new int[fontCount];
        for (var index = 0; index < directoryOffsets.Length; index++)
        {
            var offset = BinaryPrimitives.ReadUInt32BigEndian(bytes[(12 + index * 4)..]);
            if (offset > int.MaxValue || offset < headerLength || offset % 4 != 0 ||
                offset > bytes.Length - 12)
            {
                throw new InvalidDataException("A TTC face directory offset is invalid.");
            }

            var directoryOffset = (int)offset;
            var tableCount = BinaryPrimitives.ReadUInt16BigEndian(bytes[(directoryOffset + 4)..]);
            var directoryLength = checked(12 + tableCount * 16);
            if (tableCount == 0 || tableCount > MaximumTableCount ||
                directoryLength > bytes.Length - directoryOffset)
            {
                throw new InvalidDataException("A TTC face directory is invalid or truncated.");
            }

            directoryOffsets[index] = directoryOffset;
            protectedRanges.Add((directoryOffset, directoryOffset + directoryLength));
        }

        protectedRanges.Sort((left, right) => left.Start.CompareTo(right.Start));
        for (var index = 1; index < protectedRanges.Count; index++)
        {
            if (protectedRanges[index - 1].End > protectedRanges[index].Start)
            {
                throw new InvalidDataException("The TTC header and face directories overlap.");
            }
        }

        if (version == 0x00020000)
        {
            var dsigOffset = 12 + offsetsLength;
            var dsigTag = BinaryPrimitives.ReadUInt32BigEndian(bytes[dsigOffset..]);
            var dsigLength = BinaryPrimitives.ReadUInt32BigEndian(bytes[(dsigOffset + 4)..]);
            var dsigDataOffset = BinaryPrimitives.ReadUInt32BigEndian(bytes[(dsigOffset + 8)..]);
            if (dsigTag == 0x44534947)
            {
                if (dsigLength == 0 || dsigDataOffset < headerLength || dsigDataOffset > bytes.Length ||
                    dsigLength > bytes.Length - dsigDataOffset)
                {
                    throw new InvalidDataException("The TTC DSIG range is invalid.");
                }

                var dsigRange = ((int)dsigDataOffset, checked((int)(dsigDataOffset + dsigLength)));
                if (protectedRanges.Any(range => dsigRange.Item1 < range.End && dsigRange.Item2 > range.Start))
                {
                    throw new InvalidDataException("The TTC DSIG overlaps the header or a face directory.");
                }

                protectedRanges.Add(dsigRange);
                protectedRanges.Sort((left, right) => left.Start.CompareTo(right.Start));
            }
            else if (dsigTag != 0 || dsigLength != 0 || dsigDataOffset != 0)
            {
                throw new InvalidDataException("The TTC DSIG fields are invalid.");
            }
        }

        var fonts = new SfntFont[directoryOffsets.Length];
        var checksumBlocks = BuildCollectionChecksumBlocks(snapshot);
        var sharedTables = new Dictionary<(int Offset, int Length, bool IsHead, uint Checksum), ReadOnlyByteMemoryManager>();
        for (var index = 0; index < fonts.Length; index++)
        {
            fonts[index] = ReadFace(snapshot, directoryOffsets[index], protectedRanges, validationLevel,
                sharedTables, snapshot, checksumBlocks);
        }

        return Array.AsReadOnly(fonts);
    }

    /// <summary>Reads a standalone font or every face in a TrueType Collection from a stream.</summary>
    /// <param name="source">The readable stream containing the font bytes.</param>
    /// <returns>The font faces in collection order.</returns>
    public static IReadOnlyList<SfntFont> ReadCollection(Stream source) =>
        ReadCollection(source, SfntValidationLevel.Compatible);

    /// <summary>Reads a font or collection from a stream with the specified validation level.</summary>
    /// <param name="source">The readable stream containing the font bytes.</param>
    /// <param name="validationLevel">The directory metadata validation level.</param>
    /// <returns>The font faces in collection order.</returns>
    public static IReadOnlyList<SfntFont> ReadCollection(Stream source, SfntValidationLevel validationLevel)
    {
        ValidateLevel(validationLevel);
        return ReadCollection(ReadAll(source), validationLevel);
    }

    /// <summary>Reads an SFNT or TTC stream with a caller-specified input size limit.</summary>
    /// <param name="source">The readable stream containing the font bytes.</param>
    /// <param name="validationLevel">The directory metadata validation level.</param>
    /// <param name="maxInputBytes">The maximum number of input bytes.</param>
    /// <returns>The font faces in collection order.</returns>
    /// <exception cref="InvalidDataException">The input exceeds the limit or is malformed.</exception>
    public static IReadOnlyList<SfntFont> ReadCollection(
        Stream source, SfntValidationLevel validationLevel, int maxInputBytes)
    {
        ValidateLevel(validationLevel);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInputBytes);
        return ReadCollection(ReadAll(source, maxInputBytes), validationLevel);
    }

    private static ReadOnlyMemory<byte> ReadAll(Stream source, int? maxInputBytes = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
        {
            throw new ArgumentException("The source stream must be readable.", nameof(source));
        }

        using var buffer = new MemoryStream();
        if (maxInputBytes is not { } limit)
        {
            source.CopyTo(buffer);
        }
        else
        {
            var chunk = new byte[Math.Min(limit, 81920)];
            while (buffer.Length < limit)
            {
                var read = source.Read(chunk, 0, (int)Math.Min(chunk.Length, limit - buffer.Length));
                if (read == 0)
                {
                    break;
                }

                buffer.Write(chunk, 0, read);
            }

            if (buffer.Length == limit && source.ReadByte() != -1)
            {
                throw new InvalidDataException("The font input exceeds the size limit.");
            }
        }

        if (!buffer.TryGetBuffer(out var contents))
        {
            throw new InvalidOperationException("The font input buffer is not accessible.");
        }

        return new ReadOnlyMemory<byte>(contents.Array!, contents.Offset, checked((int)buffer.Length));
    }

    private static SfntFont ReadFace(
        ReadOnlyMemory<byte> data,
        int directoryOffset,
        IReadOnlyList<(int Start, int End)>? protectedRanges,
        SfntValidationLevel validationLevel,
        Dictionary<(int Offset, int Length, bool IsHead, uint Checksum), ReadOnlyByteMemoryManager>? sharedTables = null,
        byte[]? collectionSnapshot = null,
        uint[]? checksumBlocks = null)
    {
        var bytes = data.Span;
        if (directoryOffset < 0 || directoryOffset > bytes.Length - 12)
        {
            throw new InvalidDataException("The font is shorter than an SFNT header.");
        }

        var scalerType = BinaryPrimitives.ReadUInt32BigEndian(bytes[directoryOffset..]);
        if (scalerType is not (TrueTypeScaler or AppleTrueTypeScaler or OpenTypeScaler))
        {
            throw new InvalidDataException("The font uses an unsupported SFNT signature.");
        }

        var tableCount = BinaryPrimitives.ReadUInt16BigEndian(bytes[(directoryOffset + 4)..]);
        if (tableCount == 0)
        {
            throw new InvalidDataException("The SFNT font has no tables.");
        }

        if (tableCount > MaximumTableCount)
        {
            throw new InvalidDataException("The SFNT font has too many tables.");
        }

        var searchRange = CalculateSearchRange(tableCount);
        var entrySelector = (ushort)Math.Log2(searchRange / 16);
        var rangeShift = checked((ushort)(tableCount * 16 - searchRange));
        if (validationLevel == SfntValidationLevel.Strict &&
            (BinaryPrimitives.ReadUInt16BigEndian(bytes[(directoryOffset + 6)..]) != searchRange ||
            BinaryPrimitives.ReadUInt16BigEndian(bytes[(directoryOffset + 8)..]) != entrySelector ||
            BinaryPrimitives.ReadUInt16BigEndian(bytes[(directoryOffset + 10)..]) != rangeShift))
        {
            throw new InvalidDataException("The SFNT table directory search fields are invalid.");
        }

        var directoryLength = checked(12 + tableCount * 16);
        if (directoryLength > bytes.Length - directoryOffset)
        {
            throw new InvalidDataException("The SFNT table directory is truncated.");
        }

        var tags = new HashSet<string>(StringComparer.Ordinal);
        var records = new (string Tag, int Offset, int Length, uint Checksum)[tableCount];
        var ranges = new List<(uint Offset, uint Length, string Tag)>(tableCount);
        for (var index = 0; index < tableCount; index++)
        {
            var record = bytes.Slice(directoryOffset + 12 + index * 16, 16);
            if (!IsValidTagBytes(record[..4]))
            {
                throw new InvalidDataException("The font contains an invalid table tag.");
            }

            var tag = Encoding.ASCII.GetString(record[..4]);
            var expectedChecksum = BinaryPrimitives.ReadUInt32BigEndian(record[4..]);
            var offset = BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
            var length = BinaryPrimitives.ReadUInt32BigEndian(record[12..]);

            if (!tags.Add(tag))
            {
                throw new InvalidDataException($"The font contains a duplicate '{tag}' table.");
            }

            if (offset > int.MaxValue || length > int.MaxValue ||
                (protectedRanges is null
                    ? offset < directoryOffset + directoryLength
                    : OverlapsProtectedRange(protectedRanges, offset, length)) ||
                offset > bytes.Length || length > bytes.Length - (int)offset)
            {
                throw new InvalidDataException($"The '{tag}' table points outside the font data.");
            }

            if (offset % 4 != 0)
            {
                throw new InvalidDataException($"The '{tag}' table offset is not four-byte aligned.");
            }

            records[index] = (tag, (int)offset, (int)length, expectedChecksum);
            if (length != 0)
            {
                ranges.Add((offset, length, tag));
            }
        }

        ranges.Sort((left, right) => left.Offset.CompareTo(right.Offset));
        for (var index = 1; index < ranges.Count; index++)
        {
            var previous = ranges[index - 1];
            var current = ranges[index];
            if ((ulong)previous.Offset + previous.Length > current.Offset)
            {
                throw new InvalidDataException($"The '{previous.Tag}' and '{current.Tag}' tables overlap.");
            }
        }

        var tables = new Dictionary<string, ReadOnlyByteMemoryManager>(tableCount, StringComparer.Ordinal);
        foreach (var (tag, offset, length, expectedChecksum) in records)
        {
            var key = (offset, length, tag == HeadTag, expectedChecksum);
            if (sharedTables is not null && sharedTables.TryGetValue(key, out var shared))
            {
                tables.Add(tag, shared);
                continue;
            }

            var tableBuffer = collectionSnapshot ?? bytes.Slice(offset, length).ToArray();
            var tableOffset = collectionSnapshot is null ? 0 : offset;
            var tableData = tableBuffer.AsSpan(tableOffset, length);
            var actualChecksum = checksumBlocks is null
                ? CalculateChecksum(tableData)
                : CalculateCollectionChecksum(bytes, offset, length, checksumBlocks);
            if (tag == HeadTag)
            {
                if (tableData.Length < 12)
                {
                    throw new InvalidDataException("The 'head' table is truncated.");
                }

                var adjustment = BinaryPrimitives.ReadUInt32BigEndian(tableData[8..]);
                if (unchecked(actualChecksum - adjustment) != expectedChecksum)
                {
                    throw new InvalidDataException("The 'head' table checksum is invalid.");
                }
            }
            else if (actualChecksum != expectedChecksum)
            {
                throw new InvalidDataException($"The '{tag}' table checksum is invalid.");
            }

            var table = new ReadOnlyByteMemoryManager(tableBuffer, tableOffset, length);
            tables.Add(tag, table);
            sharedTables?.Add(key, table);
        }

        return new SfntFont(scalerType, tables);
    }

    private static bool OverlapsProtectedRange(IReadOnlyList<(int Start, int End)> ranges, uint offset, uint length)
    {
        var first = 0;
        var last = ranges.Count;
        while (first < last)
        {
            var middle = first + (last - first) / 2;
            if ((uint)ranges[middle].End <= offset)
            {
                first = middle + 1;
            }
            else
            {
                last = middle;
            }
        }

        return first < ranges.Count && (ulong)offset + length > (uint)ranges[first].Start;
    }

    /// <summary>Creates a font container from raw table data.</summary>
    /// <param name="kind">The SFNT scaler signature to use.</param>
    /// <param name="tables">The font tables.</param>
    /// <returns>A new font container.</returns>
    public static SfntFont Create(SfntContainerKind kind, IEnumerable<FontTable> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);

        var data = new Dictionary<string, ReadOnlyByteMemoryManager>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            ArgumentNullException.ThrowIfNull(table);
            ValidateTag(table.Tag);
            if (!data.TryAdd(table.Tag, new ReadOnlyByteMemoryManager(table.Data.ToArray())))
            {
                throw new ArgumentException($"A '{table.Tag}' table was supplied more than once.", nameof(tables));
            }
        }

        var scalerType = kind switch
        {
            SfntContainerKind.TrueType => TrueTypeScaler,
            SfntContainerKind.OpenType => OpenTypeScaler,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return new SfntFont(scalerType, data);
    }

    /// <summary>Attempts to retrieve a table by its four-character tag.</summary>
    /// <param name="tag">The table tag.</param>
    /// <param name="data">The table bytes, or an empty memory value if absent.</param>
    /// <returns><see langword="true"/> if the table exists.</returns>
    public bool TryGetTable(string tag, out ReadOnlyMemory<byte> data)
    {
        ValidateTag(tag);
        if (_tables.TryGetValue(tag, out var table))
        {
            data = table.Memory;
            return true;
        }

        data = ReadOnlyMemory<byte>.Empty;
        return false;
    }

    /// <summary>Retrieves a table by its four-character tag.</summary>
    /// <param name="tag">The table tag.</param>
    /// <returns>The table bytes.</returns>
    /// <exception cref="KeyNotFoundException">The font does not contain the requested table.</exception>
    public ReadOnlyMemory<byte> GetTable(string tag)
    {
        ValidateTag(tag);
        return _tables.TryGetValue(tag, out var table)
            ? table.Memory
            : throw new KeyNotFoundException($"The font has no '{tag}' table.");
    }

    /// <summary>Returns a copy of this font with the specified table added or replaced.</summary>
    /// <param name="tag">The four-character table tag.</param>
    /// <param name="data">The replacement table bytes.</param>
    /// <returns>A new font container.</returns>
    public SfntFont WithTable(string tag, ReadOnlyMemory<byte> data)
    {
        ValidateTag(tag);
        var tables = CopyTables();
        tables[tag] = new ReadOnlyByteMemoryManager(data.ToArray());
        return new SfntFont(_scalerType, tables);
    }

    /// <summary>Returns a copy of this font without the specified table.</summary>
    /// <param name="tag">The four-character table tag.</param>
    /// <returns>A new font container.</returns>
    public SfntFont WithoutTable(string tag)
    {
        ValidateTag(tag);
        var tables = CopyTables();
        tables.Remove(tag);
        return new SfntFont(_scalerType, tables);
    }

    /// <summary>Serializes the font and recalculates SFNT directory and file checksums.</summary>
    /// <returns>The complete font bytes.</returns>
    /// <exception cref="InvalidOperationException">The font does not contain a valid <c>head</c> table.</exception>
    public byte[] ToArray()
    {
        if (!_tables.TryGetValue(HeadTag, out var originalHead) || originalHead.Length < 12)
        {
            throw new InvalidOperationException("Writing an SFNT font requires a valid 'head' table.");
        }

        var orderedTables = _tables.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        if (orderedTables.Length > MaximumTableCount)
        {
            throw new InvalidOperationException("An SFNT font cannot contain more than 4095 tables.");
        }

        var searchRange = CalculateSearchRange(orderedTables.Length);
        var entrySelector = (ushort)Math.Log2(searchRange / 16);
        var rangeShift = checked((ushort)(orderedTables.Length * 16 - searchRange));
        var directoryEnd = checked(12 + orderedTables.Length * 16);
        var output = new byte[GetOutputLength(directoryEnd, orderedTables)];

        BinaryPrimitives.WriteUInt32BigEndian(output, _scalerType);
        BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(4), (ushort)orderedTables.Length);
        BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(6), searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(8), entrySelector);
        BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(10), rangeShift);

        var offset = directoryEnd;
        for (var index = 0; index < orderedTables.Length; index++)
        {
            var (tag, sourceData) = orderedTables[index];
            ReadOnlySpan<byte> tableData = sourceData.Span;
            if (tag == HeadTag)
            {
                var headData = sourceData.Span.ToArray();
                headData.AsSpan(8, 4).Clear();
                tableData = headData;
            }

            var record = output.AsSpan(12 + index * 16, 16);
            Encoding.ASCII.GetBytes(tag, record[..4]);
            BinaryPrimitives.WriteUInt32BigEndian(record[4..], CalculateChecksum(tableData));
            BinaryPrimitives.WriteUInt32BigEndian(record[8..], (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(record[12..], (uint)tableData.Length);
            tableData.CopyTo(output.AsSpan(offset));
            offset = Align4(offset + tableData.Length);
        }

        var adjustment = unchecked(ChecksumMagic - CalculateChecksum(output));
        var headRecordIndex = Array.FindIndex(orderedTables, item => item.Key == HeadTag);
        var headOffset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(
            output.AsSpan(12 + headRecordIndex * 16 + 8, 4)));
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(headOffset + 8, 4), adjustment);
        return output;
    }

    /// <summary>Writes the serialized font to a writable stream.</summary>
    /// <param name="destination">The stream to receive the font bytes.</param>
    public void Write(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite)
        {
            throw new ArgumentException("The destination stream must be writable.", nameof(destination));
        }

        destination.Write(ToArray());
    }

    private Dictionary<string, ReadOnlyByteMemoryManager> CopyTables() =>
        _tables.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);

    internal SfntFont ApplyTableChanges(IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes)
    {
        var tables = CopyTables();
        foreach (var (tag, data) in changes)
        {
            if (data is { } bytes)
            {
                tables[tag] = new ReadOnlyByteMemoryManager(bytes.ToArray());
            }
            else
            {
                tables.Remove(tag);
            }
        }

        return new SfntFont(_scalerType, tables);
    }

    private static GlyphOutlineKind GetOutlineKind(
        IReadOnlyDictionary<string, ReadOnlyByteMemoryManager> tables)
    {
        if (tables.ContainsKey("CFF2"))
        {
            return GlyphOutlineKind.Cff2;
        }

        if (tables.ContainsKey("CFF "))
        {
            return GlyphOutlineKind.Cff;
        }

        return tables.ContainsKey("glyf") ? GlyphOutlineKind.TrueType : GlyphOutlineKind.Unknown;
    }

    private static int GetOutputLength(
        int directoryEnd, KeyValuePair<string, ReadOnlyByteMemoryManager>[] tables)
    {
        var length = directoryEnd;
        foreach (var (_, data) in tables)
        {
            length = Align4(checked(length + data.Length));
        }

        return length;
    }

    private static ushort CalculateSearchRange(int tableCount)
    {
        var power = 1;
        while (power * 2 <= tableCount)
        {
            power *= 2;
        }

        return checked((ushort)(power * 16));
    }

    private static int Align4(int value) => checked((value + 3) & ~3);

    private static uint CalculateChecksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        var offset = 0;
        while (data.Length - offset >= sizeof(uint))
        {
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data[offset..]));
            offset += sizeof(uint);
        }

        var tailLength = data.Length - offset;
        for (var index = 0; index < tailLength; index++)
        {
            sum = unchecked(sum + ((uint)data[offset + index] << ((3 - index) * 8)));
        }

        return sum;
    }

    private static uint[] BuildCollectionChecksumBlocks(ReadOnlySpan<byte> data)
    {
        var sums = new uint[data.Length / CollectionChecksumBlockSize + 1];
        for (var block = 1; block < sums.Length; block++)
        {
            sums[block] = unchecked(sums[block - 1] + CalculateChecksum(
                data.Slice((block - 1) * CollectionChecksumBlockSize, CollectionChecksumBlockSize)));
        }

        return sums;
    }

    private static uint CalculateCollectionChecksum(ReadOnlySpan<byte> data, int offset, int length, uint[] blocks)
    {
        // Table offsets are four-byte aligned, so cached block sums retain SFNT word alignment.
        var firstBlock = (int)(((long)offset + CollectionChecksumBlockSize - 1) / CollectionChecksumBlockSize);
        var lastBlock = (offset + (long)length) / CollectionChecksumBlockSize;
        if (firstBlock >= lastBlock)
        {
            return CalculateChecksum(data.Slice(offset, length));
        }

        var firstFullOffset = firstBlock * CollectionChecksumBlockSize;
        var lastFullOffset = (int)(lastBlock * CollectionChecksumBlockSize);
        var leading = CalculateChecksum(data.Slice(offset, firstFullOffset - offset));
        var trailing = CalculateChecksum(data.Slice(lastFullOffset, offset + length - lastFullOffset));
        return unchecked(leading + blocks[(int)lastBlock] - blocks[firstBlock] + trailing);
    }

    private static bool IsValidTag(string tag) =>
        tag.Length == 4 && tag.All(character => character is >= ' ' and <= '~');

    private static bool IsValidTagBytes(ReadOnlySpan<byte> tag)
    {
        foreach (var value in tag)
        {
            if (value is < 0x20 or > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    internal static void ValidateTag(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (!IsValidTag(tag))
        {
            throw new ArgumentException("An SFNT table tag must contain four printable ASCII characters.", nameof(tag));
        }
    }

    private static void ValidateLevel(SfntValidationLevel validationLevel)
    {
        if (validationLevel is not (SfntValidationLevel.Strict or SfntValidationLevel.Compatible))
        {
            throw new ArgumentOutOfRangeException(nameof(validationLevel));
        }
    }

    private sealed unsafe class ReadOnlyByteMemoryManager : MemoryManager<byte>
    {
        private readonly byte[] _data;
        private readonly int _offset;

        public ReadOnlyByteMemoryManager(byte[] data) : this(data, 0, data.Length)
        {
        }

        public ReadOnlyByteMemoryManager(byte[] data, int offset, int length)
        {
            _data = data;
            _offset = offset;
            Length = length;
        }

        public int Length { get; }
        public ReadOnlySpan<byte> Span => _data.AsSpan(_offset, Length);

        public override Span<byte> GetSpan() => _data.AsSpan(_offset, Length);

        public override MemoryHandle Pin(int elementIndex = 0)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(elementIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(elementIndex, Length);
            var handle = GCHandle.Alloc(_data, GCHandleType.Pinned);
            return new MemoryHandle((byte*)handle.AddrOfPinnedObject() + _offset + elementIndex, handle, this);
        }

        public override void Unpin()
        {
        }

        protected override void Dispose(bool disposing)
        {
        }
    }
}
