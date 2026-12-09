using System.Buffers.Binary;

namespace Sang.Fonts;

/// <summary>Reads TrueType <c>glyf</c> outlines in font units.</summary>
public sealed partial class TrueTypeGlyphReader
{
    private const int MaximumGlyphVisits = 1_000_000;
    private const int MaximumExpandedPoints = 4_000_000;
    private readonly byte[] _glyf;
    private readonly int[] _offsets;
    private readonly int[] _encodedLengths;

    internal bool HasInstructions { get; private set; }

    /// <summary>Creates a reader for a font with TrueType outlines.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <exception cref="InvalidDataException">A required table is missing or malformed.</exception>
    /// <exception cref="NotSupportedException">The font does not contain TrueType outlines.</exception>
    public TrueTypeGlyphReader(SfntFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (font.OutlineKind != GlyphOutlineKind.TrueType)
        {
            throw new NotSupportedException("The font does not have TrueType 'glyf' outlines.");
        }

        var head = Required(font, "head", 54);
        var maxp = Required(font, "maxp", 6);
        _glyf = Required(font, "glyf", 0);
        var glyphCount = U16(maxp, 4);
        var format = I16(head, 50);
        if (glyphCount == 0 || format is not (0 or 1))
        {
            throw new InvalidDataException("The glyph count or 'loca' format is invalid.");
        }

        var entrySize = format == 0 ? 2 : 4;
        var loca = Required(font, "loca", (glyphCount + 1) * entrySize);
        _offsets = new int[glyphCount + 1];
        _encodedLengths = new int[glyphCount];
        for (var index = 0; index < _offsets.Length; index++)
        {
            var value = format == 0
                ? (uint)U16(loca, index * 2) * 2
                : U32(loca, index * 4);
            if (value > _glyf.Length || index > 0 && value < _offsets[index - 1])
            {
                throw new InvalidDataException("The 'loca' table has invalid glyph offsets.");
            }

            _offsets[index] = (int)value;
        }
    }

    /// <summary>Gets the number of glyphs in the font.</summary>
    public int GlyphCount => _offsets.Length - 1;

    internal ReadOnlyMemory<byte> GetGlyphData(int glyphId) =>
        _glyf.AsMemory(_offsets[glyphId], _encodedLengths[glyphId]);

    /// <summary>Reads the outline of a glyph by its zero-based ID.</summary>
    /// <param name="glyphId">The glyph ID.</param>
    /// <returns>The glyph's closed contours.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The glyph ID is outside the font.</exception>
    /// <exception cref="InvalidDataException">The glyph data is malformed.</exception>
    /// <exception cref="NotSupportedException">The glyph uses unsupported flags or exceeds the per-glyph work limits.</exception>
    public GlyphOutline ReadGlyph(int glyphId) => ReadGlyph(glyphId, null);

    internal GlyphOutline ReadGlyph(int glyphId, GlyphWorkBudget? aggregateBudget) =>
        ReadGlyphWithPointCount(glyphId, aggregateBudget).Outline;

    internal (GlyphOutline Outline, int PointCount) ReadGlyphWithPointCount(
        int glyphId, GlyphWorkBudget? aggregateBudget)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(glyphId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(glyphId, GlyphCount);
        var contours = ReadGlyphNodes(glyphId, [], new GlyphReadBudget(aggregateBudget));
        return (new GlyphOutline(contours.Select(ToContour)), contours.Sum(contour => contour.Length));
    }

    private List<GlyphNode[]> ReadGlyphNodes(int glyphId, HashSet<int> active, GlyphReadBudget budget)
    {
        budget.ConsumeVisit();
        if (++budget.GlyphVisits > MaximumGlyphVisits)
        {
            throw new NotSupportedException("The TrueType glyph exceeds the composite expansion work limit.");
        }

        if (glyphId >= GlyphCount || active.Count >= 64 || !active.Add(glyphId))
        {
            throw new InvalidDataException("A TrueType composite glyph has an invalid or recursive component.");
        }

        try
        {
            return ReadGlyphNodesCore(glyphId, active, budget);
        }
        finally
        {
            active.Remove(glyphId);
        }
    }

    private List<GlyphNode[]> ReadGlyphNodesCore(int glyphId, HashSet<int> active, GlyphReadBudget budget)
    {
        var data = _glyf.AsSpan(_offsets[glyphId], _offsets[glyphId + 1] - _offsets[glyphId]);
        if (data.IsEmpty)
        {
            return [];
        }

        Ensure(data, 0, 10);
        var contourCount = I16(data, 0);
        if (contourCount == -1)
        {
            var result = ReadComposite(data, active, budget, out var length);
            _encodedLengths[glyphId] = length;
            return result;
        }

        if (contourCount < -1)
        {
            throw new InvalidDataException("The TrueType glyph contour count is invalid.");
        }

        if (contourCount == 0)
        {
            if (data.Length >= 12)
            {
                var emptyInstructionLength = U16(data, 10);
                Ensure(data, 12, emptyInstructionLength);
                HasInstructions |= emptyInstructionLength != 0;
                _encodedLengths[glyphId] = 12 + emptyInstructionLength;
            }
            else
            {
                _encodedLengths[glyphId] = 10;
            }

            return [];
        }

        var position = 10;
        Ensure(data, position, contourCount * 2 + 2);
        var endpoints = new ushort[contourCount];
        for (var index = 0; index < contourCount; index++)
        {
            endpoints[index] = U16(data, position);
            if (index > 0 && endpoints[index] <= endpoints[index - 1])
            {
                throw new InvalidDataException("TrueType contour endpoints are not strictly increasing.");
            }

            position += 2;
        }

        var pointCount = endpoints[^1] + 1;
        budget.AddPoints(pointCount);
        var instructionLength = U16(data, position);
        HasInstructions |= instructionLength != 0;
        position += 2;
        Ensure(data, position, instructionLength);
        position += instructionLength;
        var flags = ReadFlags(data, ref position, pointCount);
        var x = ReadCoordinates(data, ref position, flags, 0x02, 0x10);
        var y = ReadCoordinates(data, ref position, flags, 0x04, 0x20);
        _encodedLengths[glyphId] = position;

        var contours = new List<GlyphNode[]>(contourCount);
        var start = 0;
        foreach (var endpoint in endpoints)
        {
            var points = new GlyphNode[endpoint - start + 1];
            for (var index = 0; index < points.Length; index++)
            {
                var pointIndex = start + index;
                points[index] = new GlyphNode(new FontPoint(x[pointIndex], y[pointIndex]), (flags[pointIndex] & 1) != 0);
            }

            contours.Add(points);
            start = endpoint + 1;
        }

        return contours;
    }

    private static byte[] ReadFlags(ReadOnlySpan<byte> data, ref int position, int count)
    {
        var flags = new byte[count];
        for (var index = 0; index < count; index++)
        {
            Ensure(data, position, 1);
            var flag = data[position++];
            if ((flag & 0x80) != 0)
            {
                throw new NotSupportedException("Cubic TrueType point flags are not supported.");
            }

            flags[index] = flag;
            if ((flag & 0x08) != 0)
            {
                Ensure(data, position, 1);
                var repeat = data[position++];
                if (repeat > count - index - 1)
                {
                    throw new InvalidDataException("A TrueType point flag repeat exceeds the point count.");
                }

                for (var repeated = 0; repeated < repeat; repeated++)
                {
                    flags[++index] = flag;
                }
            }
        }

        return flags;
    }

    private static double[] ReadCoordinates(
        ReadOnlySpan<byte> data, ref int position, byte[] flags, byte shortBit, byte sameBit)
    {
        var coordinates = new double[flags.Length];
        long current = 0;
        for (var index = 0; index < flags.Length; index++)
        {
            if ((flags[index] & shortBit) != 0)
            {
                Ensure(data, position, 1);
                var magnitude = data[position++];
                current += (flags[index] & sameBit) != 0 ? magnitude : -magnitude;
            }
            else if ((flags[index] & sameBit) == 0)
            {
                Ensure(data, position, 2);
                current += I16(data, position);
                position += 2;
            }

            coordinates[index] = current;
        }

        return coordinates;
    }

    private static GlyphContour ToContour(GlyphNode[] nodes)
    {
        var first = nodes[0];
        var last = nodes[^1];
        var start = first.OnCurve ? first.Point : last.OnCurve ? last.Point : Midpoint(last.Point, first.Point);
        var index = first.OnCurve ? 1 : 0;
        var end = !first.OnCurve && last.OnCurve ? nodes.Length - 1 : nodes.Length;
        var current = start;
        FontPoint? control = null;
        var segments = new List<OutlineSegment>();

        for (; index < end; index++)
        {
            var node = nodes[index];
            if (!node.OnCurve)
            {
                if (control is { } previous)
                {
                    var middle = Midpoint(previous, node.Point);
                    segments.Add(new QuadraticSegment(previous, middle));
                    current = middle;
                }

                control = node.Point;
            }
            else
            {
                segments.Add(control is { } c
                    ? new QuadraticSegment(c, node.Point)
                    : new LineSegment(node.Point));
                current = node.Point;
                control = null;
            }
        }

        if (control is { } finalControl)
        {
            segments.Add(new QuadraticSegment(finalControl, start));
        }
        else if (current != start)
        {
            segments.Add(new LineSegment(start));
        }

        return new GlyphContour(start, segments);
    }

    private static FontPoint Midpoint(FontPoint first, FontPoint second) =>
        new((first.X + second.X) / 2, (first.Y + second.Y) / 2);

    private static byte[] Required(SfntFont font, string tag, int minLength)
    {
        if (!font.TryGetTable(tag, out var data) || data.Length < minLength)
        {
            throw new InvalidDataException($"The '{tag}' table is missing or truncated.");
        }

        return data.ToArray();
    }

    private static void Ensure(ReadOnlySpan<byte> data, int offset, int length)
    {
        if (offset > data.Length || length > data.Length - offset)
        {
            throw new InvalidDataException("The TrueType glyph data is truncated.");
        }
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static short I16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt16BigEndian(data[offset..]);

    private static uint U32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    private readonly record struct GlyphNode(FontPoint Point, bool OnCurve);

    private sealed class GlyphReadBudget(GlyphWorkBudget? aggregateBudget)
    {
        internal int GlyphVisits;
        private int _points;

        internal void ConsumeVisit() => aggregateBudget?.Consume(1);

        internal void AddPoints(int count)
        {
            if (count > MaximumExpandedPoints - _points)
            {
                throw new NotSupportedException("The TrueType glyph exceeds the expanded point work limit.");
            }

            aggregateBudget?.Consume(count);
            _points += count;
        }
    }
}
