using System.Collections.ObjectModel;

namespace Sang.Fonts;

/// <summary>Information about a glyph and its character mappings.</summary>
public sealed class FontGlyphInfo
{
    private readonly ReadOnlyCollection<int> _codePoints;

    internal FontGlyphInfo(int glyphId, string? name, GlyphMetrics metrics, IEnumerable<int> codePoints)
    {
        GlyphId = glyphId;
        Name = name;
        Metrics = metrics;
        _codePoints = Array.AsReadOnly(codePoints.ToArray());
    }

    /// <summary>Gets the zero-based glyph ID.</summary>
    public int GlyphId { get; }

    /// <summary>Gets the PostScript glyph name, if the font defines one.</summary>
    public string? Name { get; }

    /// <summary>Gets the horizontal glyph metrics.</summary>
    public GlyphMetrics Metrics { get; }

    /// <summary>Gets Unicode scalar values, or symbol codes when the selected map is a symbol map.</summary>
    public IReadOnlyList<int> CodePoints => _codePoints;
}

/// <summary>Font-wide information and a character-indexed glyph list.</summary>
public sealed class FontInfo
{
    private readonly ReadOnlyCollection<FontGlyphInfo> _glyphs;

    private FontInfo(
        FontMetrics metrics, CharacterMap characters, FontNames names,
        Os2Metrics os2, PostMetrics post, FontGlyphInfo[] glyphs)
    {
        Metrics = metrics;
        Characters = characters;
        Names = names;
        Os2 = os2;
        Post = post;
        _glyphs = Array.AsReadOnly(glyphs);
    }

    /// <summary>Gets the font-wide and per-glyph horizontal metrics.</summary>
    public FontMetrics Metrics { get; }

    /// <summary>Gets the selected Unicode or Windows symbol character map.</summary>
    public CharacterMap Characters { get; }

    /// <summary>Gets the decoded Unicode font names.</summary>
    public FontNames Names { get; }

    /// <summary>Gets OS/2 style and typographic metrics.</summary>
    public Os2Metrics Os2 { get; }

    /// <summary>Gets the PostScript table's common metrics.</summary>
    public PostMetrics Post { get; }

    /// <summary>Gets the glyph list in glyph ID order.</summary>
    public IReadOnlyList<FontGlyphInfo> Glyphs => _glyphs;

    /// <summary>Reads the font metadata and constructs the glyph list.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <returns>The font information and glyphs.</returns>
    /// <exception cref="InvalidDataException">A required table or mapping is malformed.</exception>
    /// <exception cref="NotSupportedException">A required table format is unsupported.</exception>
    public static FontInfo Read(SfntFont font) => Read(font, FontNames.DefaultMaxReferencedStringBytes);

    /// <summary>Reads font information with a limit on referenced name string bytes.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <param name="maxReferencedNameBytes">Maximum sum of name and language-tag byte lengths.</param>
    /// <returns>The font information and glyphs.</returns>
    public static FontInfo Read(SfntFont font, int maxReferencedNameBytes) =>
        Read(font, maxReferencedNameBytes, int.MaxValue);

    /// <summary>Reads font information with limits on referenced names and character mappings.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <param name="maxReferencedNameBytes">Maximum sum of name and language-tag byte lengths.</param>
    /// <param name="maxCharacterMappings">Maximum number of nonzero mappings in the selected character map.</param>
    /// <returns>The font information and glyphs.</returns>
    /// <exception cref="NotSupportedException">A resource limit is exceeded or a required table format is unsupported.</exception>
    public static FontInfo Read(SfntFont font, int maxReferencedNameBytes, int maxCharacterMappings) =>
        Read(font, maxReferencedNameBytes, maxCharacterMappings, out _);

    internal static FontInfo Read(
        SfntFont font, int maxReferencedNameBytes, int maxCharacterMappings, out CffCharStrings? cffCharStrings)
    {
        cffCharStrings = null;
        ArgumentNullException.ThrowIfNull(font);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxReferencedNameBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCharacterMappings);
        var metrics = FontMetrics.Read(font);
        var characters = CharacterMap.Read(font);
        if (characters.Mappings.Count > maxCharacterMappings)
        {
            throw new NotSupportedException("The font exceeds the character mapping limit.");
        }

        var names = FontNames.Read(font, maxReferencedNameBytes);
        var os2 = Os2Metrics.Read(font);
        var post = PostMetrics.Read(font);
        string?[] glyphNames;
        if (font.OutlineKind == GlyphOutlineKind.Cff)
        {
            cffCharStrings = CffCharStrings.Read(font);
            glyphNames = Enumerable.Range(0, metrics.GlyphCount).Select(cffCharStrings.GetGlyphName).ToArray();
        }
        else
        {
            glyphNames = PostGlyphNames.Read(font, metrics.GlyphCount);
        }
        var codePoints = new List<int>[metrics.GlyphCount];

        // CharacterMap enumerates non-overlapping segments in code-point order.
        foreach (var (codePoint, glyphId) in characters.Mappings)
        {
            if (glyphId >= codePoints.Length)
            {
                throw new InvalidDataException("A 'cmap' glyph ID is outside the font's glyph list.");
            }

            (codePoints[glyphId] ??= []).Add(codePoint);
        }

        var glyphs = new FontGlyphInfo[metrics.GlyphCount];
        for (var glyphId = 0; glyphId < glyphs.Length; glyphId++)
        {
            glyphs[glyphId] = new FontGlyphInfo(
                glyphId, glyphNames[glyphId], metrics.GetGlyphMetrics(glyphId), codePoints[glyphId] ?? []);
        }

        return new FontInfo(metrics, characters, names, os2, post, glyphs);
    }
}
