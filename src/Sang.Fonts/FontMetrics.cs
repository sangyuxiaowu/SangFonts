using System.Buffers.Binary;

namespace Sang.Fonts;

/// <summary>Horizontal metrics for an individual glyph, in font units.</summary>
/// <param name="AdvanceWidth">The horizontal advance width.</param>
/// <param name="LeftSideBearing">The horizontal left side bearing.</param>
public readonly record struct GlyphMetrics(ushort AdvanceWidth, short LeftSideBearing);

/// <summary>Basic font-wide and per-glyph horizontal metrics.</summary>
public sealed class FontMetrics
{
    private readonly GlyphMetrics[] _glyphs;

    private FontMetrics(
        ushort unitsPerEm, short ascender, short descender, short lineGap, GlyphMetrics[] glyphs)
    {
        UnitsPerEm = unitsPerEm;
        Ascender = ascender;
        Descender = descender;
        LineGap = lineGap;
        _glyphs = glyphs;
    }

    /// <summary>Gets the number of font units per em.</summary>
    public ushort UnitsPerEm { get; }

    /// <summary>Gets the horizontal ascender in font units.</summary>
    public short Ascender { get; }

    /// <summary>Gets the horizontal descender in font units.</summary>
    public short Descender { get; }

    /// <summary>Gets the horizontal line gap in font units.</summary>
    public short LineGap { get; }

    /// <summary>Gets the number of glyphs in the font.</summary>
    public int GlyphCount => _glyphs.Length;

    /// <summary>Returns the horizontal metrics of a glyph by its zero-based glyph ID.</summary>
    /// <param name="glyphId">The glyph ID.</param>
    /// <returns>The glyph's advance width and left side bearing.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The glyph ID is outside the font.</exception>
    public GlyphMetrics GetGlyphMetrics(int glyphId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(glyphId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(glyphId, _glyphs.Length);
        return _glyphs[glyphId];
    }

    /// <summary>Reads the required horizontal metrics tables from a font container.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <returns>The font-wide and glyph metrics.</returns>
    /// <exception cref="InvalidDataException">A required table is missing or malformed.</exception>
    public static FontMetrics Read(SfntFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        var head = RequiredTable(font, "head", 54);
        var maxp = RequiredTable(font, "maxp", 6);
        var hhea = RequiredTable(font, "hhea", 36);
        var unitsPerEm = UInt16(head, 18);
        var glyphCount = UInt16(maxp, 4);
        var longMetricCount = UInt16(hhea, 34);

        if (unitsPerEm is < 16 or > 16384)
        {
            throw new InvalidDataException("The 'head' table has an invalid unitsPerEm value.");
        }

        if (glyphCount == 0 || longMetricCount == 0 || longMetricCount > glyphCount)
        {
            throw new InvalidDataException("The 'maxp' and 'hhea' tables contain invalid metric counts.");
        }

        var hmtx = RequiredTable(font, "hmtx", longMetricCount * 4 + (glyphCount - longMetricCount) * 2);
        var glyphs = new GlyphMetrics[glyphCount];
        ushort advance = 0;
        for (var glyphId = 0; glyphId < glyphCount; glyphId++)
        {
            int bearingOffset;
            if (glyphId < longMetricCount)
            {
                var offset = glyphId * 4;
                advance = UInt16(hmtx, offset);
                bearingOffset = offset + 2;
            }
            else
            {
                bearingOffset = longMetricCount * 4 + (glyphId - longMetricCount) * 2;
            }

            glyphs[glyphId] = new GlyphMetrics(advance, Int16(hmtx, bearingOffset));
        }

        return new FontMetrics(unitsPerEm, Int16(hhea, 4), Int16(hhea, 6), Int16(hhea, 8), glyphs);
    }

    private static ReadOnlySpan<byte> RequiredTable(SfntFont font, string tag, int minLength)
    {
        if (!font.TryGetTable(tag, out var data) || data.Length < minLength)
        {
            throw new InvalidDataException($"The '{tag}' table is missing or truncated.");
        }

        return data.Span;
    }

    private static ushort UInt16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static short Int16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt16BigEndian(data[offset..]);
}
