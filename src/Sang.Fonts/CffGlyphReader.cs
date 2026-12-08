namespace Sang.Fonts;

/// <summary>Reads supported CFF1 Type 2 glyph outlines in font units.</summary>
public sealed class CffGlyphReader
{
    private readonly CffCharStrings _strings;
    private readonly FontMetrics _metrics;

    internal bool HasHints { get; private set; }

    /// <summary>Creates a glyph reader for an OpenType CFF1 font.</summary>
    /// <param name="font">The SFNT font.</param>
    public CffGlyphReader(SfntFont font) : this(font, CffCharStrings.Read(font))
    {
    }

    internal CffGlyphReader(SfntFont font, CffCharStrings strings)
    {
        _strings = strings;
        if (_strings.HasUnsupportedOutlineTransform)
        {
            throw new NotSupportedException("CFF CID fonts and explicit font matrices are not yet supported.");
        }

        _metrics = FontMetrics.Read(font);
    }

    /// <summary>Gets the number of glyphs in the font.</summary>
    public int GlyphCount => _strings.GlyphCount;

    /// <summary>Reads a glyph's Type 2 outline.</summary>
    /// <param name="glyphId">The zero-based glyph ID.</param>
    /// <returns>The glyph's closed contours.</returns>
    /// <exception cref="InvalidDataException">The character string is malformed or its width disagrees with 'hmtx'.</exception>
    /// <exception cref="NotSupportedException">The glyph uses unsupported Type 2 operators or exceeds the per-glyph work limit.</exception>
    public GlyphOutline ReadGlyph(int glyphId) => ReadGlyph(glyphId, null);

    internal GlyphOutline ReadGlyph(int glyphId, GlyphWorkBudget? aggregateBudget)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(glyphId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(glyphId, _strings.GlyphCount);
        var interpreter = new Type2Interpreter(_strings, aggregateBudget);
        var outline = interpreter.Read(_strings.GetCharStringSpan(glyphId));
        if (outline.DeclaredWidth is not { } declaredWidth ||
            declaredWidth != _metrics.GetGlyphMetrics(glyphId).AdvanceWidth)
        {
            throw new InvalidDataException(
                $"The CFF glyph {glyphId} declared width does not match the 'hmtx' advance width.");
        }

        HasHints |= interpreter.HasHints;
        return outline;
    }
}
