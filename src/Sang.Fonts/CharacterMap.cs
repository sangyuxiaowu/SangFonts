using System.Buffers.Binary;
using System.Collections;
using System.Text;

namespace Sang.Fonts;

/// <summary>A Unicode or Windows symbol character-to-glyph map from a font's <c>cmap</c> table.</summary>
public sealed class CharacterMap
{
    private readonly ReadOnlyMemory<byte> _subtable;
    private readonly Segment[] _segments;
    private readonly int _mappingCount;
    private readonly IReadOnlyDictionary<int, ushort> _mappings;

    private CharacterMap(
        ReadOnlyMemory<byte> subtable, Segment[] segments, int mappingCount, bool isSymbol, bool hasSymbolRecord)
    {
        _subtable = subtable;
        _segments = segments;
        _mappingCount = mappingCount;
        IsSymbol = isSymbol;
        HasSymbolRecord = hasSymbolRecord;
        _mappings = new GlyphMappings(this);
    }

    /// <summary>Gets whether the selected map uses Windows symbol codes rather than Unicode characters.</summary>
    public bool IsSymbol { get; }

    internal bool HasSymbolRecord { get; }

    /// <summary>Gets the exact mapped Unicode scalars or symbol codes and their glyph IDs.</summary>
    public IReadOnlyDictionary<int, ushort> Mappings => _mappings;

    /// <summary>Gets the glyph ID of an exact Unicode scalar or symbol code, if mapped to a nonzero glyph.</summary>
    /// <param name="codePoint">The Unicode scalar value or symbol code stored in the selected subtable.</param>
    /// <param name="glyphId">The mapped glyph ID, or zero when absent.</param>
    /// <returns>Whether a nonzero glyph mapping exists.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The code point is not a Unicode scalar.</exception>
    public bool TryGetGlyphId(int codePoint, out ushort glyphId)
    {
        if (!Rune.IsValid(codePoint))
        {
            throw new ArgumentOutOfRangeException(nameof(codePoint), "A Unicode scalar value is required.");
        }

        return TryGetValue(codePoint, out glyphId);
    }

    /// <summary>Reads the preferred Unicode map, or a Windows symbol format 4 map when no Unicode record exists.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <returns>The selected character map.</returns>
    /// <exception cref="InvalidDataException">The character map is missing or malformed.</exception>
    /// <exception cref="NotSupportedException">The preferred Unicode subtable format is not supported.</exception>
    public static CharacterMap Read(SfntFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (!font.TryGetTable("cmap", out var memory) || memory.Length < 4)
        {
            throw new InvalidDataException("The 'cmap' table is missing or truncated.");
        }

        var data = memory.Span;
        if (U16(data, 0) != 0)
        {
            throw new InvalidDataException("The 'cmap' version is not supported.");
        }

        var count = U16(data, 2);
        if (data.Length < 4 + count * 8)
        {
            throw new InvalidDataException("The 'cmap' encoding records are truncated.");
        }

        var bestPriority = int.MaxValue;
        uint bestOffset = 0;
        var hasSymbolRecord = false;
        for (var index = 0; index < count; index++)
        {
            var record = 4 + index * 8;
            var platform = U16(data, record);
            var encoding = U16(data, record + 2);
            hasSymbolRecord |= platform == 3 && encoding == 0;
            var priority = Priority(platform, encoding);
            if (priority >= bestPriority)
            {
                continue;
            }

            bestPriority = priority;
            bestOffset = U32(data, record + 4);
        }

        if (bestPriority == int.MaxValue)
        {
            throw new NotSupportedException("The font has no supported Unicode or Windows symbol encoding record.");
        }

        if (bestOffset > data.Length - 2 || bestOffset < 4 + count * 8)
        {
            throw new InvalidDataException("The selected 'cmap' subtable offset is invalid.");
        }

        var subtable = memory[(int)bestOffset..];
        var isSymbol = bestPriority == 8;
        if (isSymbol && U16(subtable.Span, 0) != 4)
        {
            throw new NotSupportedException("Only Windows symbol 'cmap' format 4 is supported.");
        }
        var parsed = U16(subtable.Span, 0) switch
        {
            4 => ReadFormat4(subtable),
            12 => ReadFormat12(subtable.Span),
            13 => ReadFormat13(subtable.Span),
            var format => throw new NotSupportedException($"Unicode 'cmap' format {format} is not supported.")
        };
        return new CharacterMap(subtable, parsed.Segments, parsed.MappingCount, isSymbol, hasSymbolRecord);
    }

    private bool TryGetValue(int codePoint, out ushort glyphId)
    {
        var low = 0;
        var high = _segments.Length - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var segment = _segments[middle];
            if ((uint)codePoint < segment.Start)
            {
                high = middle - 1;
            }
            else if ((uint)codePoint > segment.End)
            {
                low = middle + 1;
            }
            else
            {
                glyphId = GetGlyphId(_subtable.Span, segment, (uint)codePoint);
                return glyphId != 0;
            }
        }

        glyphId = 0;
        return false;
    }

    private IEnumerable<KeyValuePair<int, ushort>> EnumerateMappings()
    {
        foreach (var segment in _segments)
        {
            for (var codePoint = segment.Start; codePoint <= segment.End; codePoint++)
            {
                if (!Rune.IsValid((int)codePoint))
                {
                    continue;
                }

                var glyphId = GetGlyphId(_subtable.Span, segment, codePoint);
                if (glyphId != 0)
                {
                    yield return new KeyValuePair<int, ushort>((int)codePoint, glyphId);
                }
            }
        }
    }

    private static (Segment[] Segments, int MappingCount) ReadFormat4(ReadOnlyMemory<byte> memory)
    {
        var table = memory.Span;
        if (table.Length < 16)
        {
            throw new InvalidDataException("The format 4 'cmap' subtable is truncated.");
        }

        var length = U16(table, 2);
        var segCountX2 = U16(table, 6);
        if (length > table.Length || segCountX2 == 0 || (segCountX2 & 1) != 0 ||
            length < 16 + segCountX2 * 4)
        {
            throw new InvalidDataException("The format 4 'cmap' header is invalid.");
        }

        table = table[..length];
        memory = memory[..length];
        var segmentCount = segCountX2 / 2;
        var ends = 14;
        var starts = ends + segCountX2 + 2;
        var deltas = starts + segCountX2;
        var offsets = deltas + segCountX2;
        var segments = new Segment[segmentCount];
        var mappingCount = 0;
        var previousEnd = -1;

        for (var index = 0; index < segmentCount; index++)
        {
            var start = U16(table, starts + index * 2);
            var end = U16(table, ends + index * 2);
            if (start > end || start <= previousEnd)
            {
                throw new InvalidDataException("The format 4 'cmap' segments are invalid or overlap.");
            }

            previousEnd = end;
            var delta = U16(table, deltas + index * 2);
            var rangeOffsetPosition = offsets + index * 2;
            var rangeOffset = U16(table, rangeOffsetPosition);
            if ((rangeOffset & 1) != 0)
            {
                throw new InvalidDataException("A format 4 glyph offset is not aligned.");
            }

            var segment = rangeOffset == 0
                ? new Segment(start, end, MappingKind.Delta, delta, 0)
                : new Segment(
                    start, end, MappingKind.GlyphArray, delta, rangeOffsetPosition + rangeOffset);
            if (rangeOffset != 0)
            {
                var arrayStart = segment.GlyphArrayOffset;
                var arrayEnd = arrayStart + (end - start) * 2;
                if (arrayStart < offsets + segCountX2 || arrayEnd > table.Length - 2)
                {
                    throw new InvalidDataException("A format 4 glyph offset is outside the glyph array.");
                }
            }

            segments[index] = segment;
            for (var codePoint = (uint)start; codePoint <= end; codePoint++)
            {
                if (Rune.IsValid((int)codePoint) && GetGlyphId(memory.Span, segment, codePoint) != 0)
                {
                    mappingCount++;
                }
            }
        }

        if (previousEnd != 0xFFFF)
        {
            throw new InvalidDataException("The format 4 'cmap' sentinel segment is missing.");
        }

        return (segments, mappingCount);
    }

    private static (Segment[] Segments, int MappingCount) ReadFormat12(ReadOnlySpan<byte> table) =>
        ReadFormatGroups(table, constantGlyph: false);

    private static (Segment[] Segments, int MappingCount) ReadFormat13(ReadOnlySpan<byte> table) =>
        ReadFormatGroups(table, constantGlyph: true);

    private static (Segment[] Segments, int MappingCount) ReadFormatGroups(
        ReadOnlySpan<byte> table, bool constantGlyph)
    {
        if (table.Length < 16)
        {
            throw new InvalidDataException("The Unicode group 'cmap' subtable is truncated.");
        }

        var length = U32(table, 4);
        var groups = U32(table, 12);
        if (length > table.Length || length < 16 || groups > (length - 16) / 12)
        {
            throw new InvalidDataException("The Unicode group 'cmap' header is invalid.");
        }

        var segments = new Segment[groups];
        var mappingCount = 0;
        long previousEnd = -1;
        for (var index = 0u; index < groups; index++)
        {
            var offset = checked(16 + (int)index * 12);
            var start = U32(table, offset);
            var end = U32(table, offset + 4);
            var startGlyph = U32(table, offset + 8);
            if (start > end || end > 0x10FFFF || start <= previousEnd ||
                (constantGlyph
                    ? startGlyph > ushort.MaxValue
                    : (ulong)startGlyph + end - start > ushort.MaxValue))
            {
                throw new InvalidDataException("A Unicode group 'cmap' range is invalid or overlaps another group.");
            }

            previousEnd = end;
            var glyphId = (ushort)startGlyph;
            segments[index] = new Segment(
                start, end, constantGlyph ? MappingKind.Constant : MappingKind.Linear, glyphId, 0);

            var scalarCount = CountScalars(start, end);
            if (constantGlyph)
            {
                if (glyphId != 0)
                {
                    mappingCount = checked(mappingCount + scalarCount);
                }
            }
            else
            {
                var zeroGlyphCount = startGlyph == 0 && Rune.IsValid((int)start) ? 1 : 0;
                mappingCount = checked(mappingCount + scalarCount - zeroGlyphCount);
            }
        }

        return (segments, mappingCount);
    }

    private static int CountScalars(uint start, uint end)
    {
        var count = (long)end - start + 1;
        var surrogateStart = Math.Max(start, 0xD800);
        var surrogateEnd = Math.Min(end, 0xDFFF);
        if (surrogateStart <= surrogateEnd)
        {
            count -= (long)surrogateEnd - surrogateStart + 1;
        }

        return checked((int)count);
    }

    private static ushort GetGlyphId(ReadOnlySpan<byte> table, Segment segment, uint codePoint) =>
        segment.Kind switch
        {
            MappingKind.Delta => unchecked((ushort)(codePoint + segment.Value)),
            MappingKind.GlyphArray => GetGlyphArrayId(table, segment, codePoint),
            MappingKind.Linear => (ushort)(segment.Value + codePoint - segment.Start),
            MappingKind.Constant => segment.Value,
            _ => throw new InvalidDataException("The Unicode 'cmap' segment kind is invalid.")
        };

    private static ushort GetGlyphArrayId(ReadOnlySpan<byte> table, Segment segment, uint codePoint)
    {
        var offset = segment.GlyphArrayOffset + checked((int)(codePoint - segment.Start) * 2);
        var glyphId = U16(table, offset);
        return glyphId == 0 ? (ushort)0 : unchecked((ushort)(glyphId + segment.Value));
    }

    private static int Priority(ushort platform, ushort encoding) => (platform, encoding) switch
    {
        (3, 10) => 0,
        (0, 6) => 1,
        (0, 4) => 2,
        (3, 1) => 3,
        (0, 3) => 4,
        (0, 2) => 5,
        (0, 1) => 6,
        (0, 0) => 7,
        (3, 0) => 8,
        _ => int.MaxValue
    };

    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static uint U32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    private enum MappingKind
    {
        Delta,
        GlyphArray,
        Linear,
        Constant
    }

    private readonly record struct Segment(
        uint Start, uint End, MappingKind Kind, ushort Value, int GlyphArrayOffset);

    private sealed class GlyphMappings(CharacterMap map) : IReadOnlyDictionary<int, ushort>
    {
        public int Count => map._mappingCount;
        public IEnumerable<int> Keys => map.EnumerateMappings().Select(pair => pair.Key);
        public IEnumerable<ushort> Values => map.EnumerateMappings().Select(pair => pair.Value);
        public ushort this[int key] => TryGetValue(key, out var glyphId)
            ? glyphId
            : throw new KeyNotFoundException($"The code point U+{key:X} has no glyph mapping.");

        public bool ContainsKey(int key) => TryGetValue(key, out _);
        public bool TryGetValue(int key, out ushort value) => map.TryGetValue(key, out value);
        public IEnumerator<KeyValuePair<int, ushort>> GetEnumerator() => map.EnumerateMappings().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
