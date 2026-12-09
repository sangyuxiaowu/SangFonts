using System.Collections.ObjectModel;
using System.Text;

namespace Sang.Fonts;

/// <summary>Edits glyphs, Unicode mappings, widths, and basic font metadata.</summary>
public sealed partial class FontEditor
{
    private readonly List<EditableGlyph> _glyphs = [];
    private OriginalTrueTypeGlyph[]? _originalTrueTypeGlyphs;
    private readonly Dictionary<int, int> _characterMappings = [];
    private readonly byte[] _headTemplate;
    private readonly byte[] _hheaTemplate;
    private readonly byte[] _os2Template;
    private readonly byte[] _postTemplate;
    private readonly List<ushort>? _postGlyphNameIndices;
    private readonly List<byte[]>? _postCustomNames;
    private readonly List<ushort>? _cffGlyphNameSids;
    private readonly List<byte[]>? _cffCustomStrings;
    private readonly List<FontTable> _passthroughTables;
    private readonly ReadOnlyCollection<string> _droppedTables;
    private bool _hasLinearThresholds;
    private bool _hintingRemoved;
    private (uint Range1, uint Range2)? _codePageRanges;
    private ushort? _fontSelectionFlags;
    private HashSet<int>? _caretProtectedGlyphs;
    private HashSet<int>? _gdefAttachProtectedGlyphs;
    private HashSet<int>? _gposAnchorGlyphs;
    private bool _hasGdefPointAnchors;
    private bool _hasGposPointAnchors;
    private HashSet<string>? _reservedGeneratedGlyphNames;
    private List<FontNameRecord> _nameRecords;
    private List<OpaqueNameRecord> _opaqueNameRecords;
    private readonly byte[][]? _nameLanguageTags;

    private FontEditor(
        ushort unitsPerEm,
        string familyName,
        short ascender,
        short descender,
        short lineGap,
        ushort weightClass,
        ushort widthClass,
        byte[] headTemplate,
        byte[] hheaTemplate,
        byte[] os2Template,
        byte[] postTemplate,
        List<FontNameRecord> nameRecords,
        List<OpaqueNameRecord> opaqueNameRecords,
        List<ushort>? postGlyphNameIndices = null,
        List<byte[]>? postCustomNames = null,
        List<ushort>? cffGlyphNameSids = null,
        List<byte[]>? cffCustomStrings = null,
        List<FontTable>? passthroughTables = null,
        bool hasLinearThresholds = false,
        byte[][]? nameLanguageTags = null,
        List<string>? droppedTables = null)
    {
        UnitsPerEm = unitsPerEm;
        FamilyName = familyName;
        Ascender = ascender;
        Descender = descender;
        LineGap = lineGap;
        WeightClass = weightClass;
        WidthClass = widthClass;
        _headTemplate = headTemplate;
        _hheaTemplate = hheaTemplate;
        _os2Template = os2Template;
        _postTemplate = postTemplate;
        _postGlyphNameIndices = postGlyphNameIndices;
        _postCustomNames = postCustomNames;
        _cffGlyphNameSids = cffGlyphNameSids;
        _cffCustomStrings = cffCustomStrings;
        _passthroughTables = passthroughTables ?? [];
        _droppedTables = (droppedTables ?? []).AsReadOnly();
        _hasLinearThresholds = hasLinearThresholds;
        _nameLanguageTags = nameLanguageTags;
        _nameRecords = nameRecords;
        _opaqueNameRecords = opaqueNameRecords;
        _glyphs.Add(new EditableGlyph(new GlyphOutline([]), new GlyphMetrics(0, 0)));
    }

    /// <summary>Gets the font's units per em.</summary>
    public ushort UnitsPerEm { get; }

    /// <summary>Gets the family name.</summary>
    public string FamilyName { get; private set; }

    /// <summary>Gets the horizontal ascender.</summary>
    public short Ascender { get; private set; }

    /// <summary>Gets the horizontal descender.</summary>
    public short Descender { get; private set; }

    /// <summary>Gets the horizontal line gap.</summary>
    public short LineGap { get; private set; }

    /// <summary>Gets the OS/2 weight class.</summary>
    public ushort WeightClass { get; private set; }

    /// <summary>Gets the OS/2 width class.</summary>
    public ushort WidthClass { get; private set; }

    /// <summary>Gets the number of glyphs, including the required .notdef glyph at ID zero.</summary>
    public int GlyphCount => _glyphs.Count;

    /// <summary>Gets the source tables explicitly discarded during import, including an invalidated DSIG.</summary>
    public IReadOnlyList<string> DroppedTables => _droppedTables;

    /// <summary>
    /// Gets whether the source's glyph hinting was discarded during import.
    /// Only <see cref="FontEditorTablePolicy.Drop"/> can import hinted TrueType fonts;
    /// the output carries no glyph instructions and clears the <c>head</c> "instructions may
    /// alter advance widths" flag, so small-size grid fitting and dropout control are lost.
    /// </summary>
    public bool HintingRemoved => _hintingRemoved;

    /// <summary>Gets the Unicode scalar to glyph ID mappings.</summary>
    public IReadOnlyDictionary<int, int> CharacterMappings =>
        new ReadOnlyDictionary<int, int>(_characterMappings);

    /// <summary>Creates a new font containing only an empty .notdef glyph.</summary>
    /// <param name="unitsPerEm">The font's units per em, between 16 and 16384.</param>
    /// <param name="familyName">The Unicode family name.</param>
    /// <param name="ascender">The horizontal and typographic ascender.</param>
    /// <param name="descender">The horizontal and typographic descender.</param>
    /// <param name="lineGap">The horizontal and typographic line gap.</param>
    public static FontEditor Create(
        ushort unitsPerEm,
        string familyName,
        short ascender,
        short descender,
        short lineGap = 0)
    {
        if (unitsPerEm is < 16 or > 16384)
        {
            throw new ArgumentOutOfRangeException(nameof(unitsPerEm));
        }

        ValidateFamilyName(familyName);
        var editor = new FontEditor(unitsPerEm, familyName, ascender, descender, lineGap,
            400, 5, CreateHeadTemplate(unitsPerEm), CreateHheaTemplate(),
            CreateOs2Template(), CreatePostTemplate(), CreateNameRecords(familyName), [], [0], []);
        return editor;
    }

    /// <summary>Adds a glyph and returns its new glyph ID.</summary>
    /// <param name="outline">The glyph's outline.</param>
    /// <param name="advanceWidth">The horizontal advance.</param>
    /// <param name="leftSideBearing">The horizontal left side bearing.</param>
    public int AddGlyph(GlyphOutline outline, ushort advanceWidth, short leftSideBearing)
    {
        ArgumentNullException.ThrowIfNull(outline);
        if (_glyphs.Count == ushort.MaxValue)
        {
            throw new InvalidOperationException("The font cannot contain more than 65535 glyphs.");
        }

        if (_postCustomNames is not null && _postCustomNames.Count > ushort.MaxValue - 258)
        {
            throw new InvalidOperationException("The post table cannot assign another custom glyph name.");
        }

        if (_cffCustomStrings is not null && _cffCustomStrings.Count >= ushort.MaxValue - 390)
        {
            throw new InvalidOperationException("The CFF charset cannot assign another custom glyph name.");
        }

        var glyphName = ReserveGeneratedGlyphName(_glyphs.Count);
        _glyphs.Add(new EditableGlyph(outline, new GlyphMetrics(advanceWidth, leftSideBearing)));
        if (_postGlyphNameIndices is not null && _postCustomNames is not null)
        {
            var name = Encoding.ASCII.GetBytes(glyphName);
            _postGlyphNameIndices.Add(checked((ushort)(258 + _postCustomNames.Count)));
            _postCustomNames.Add(name);
        }

        if (_cffGlyphNameSids is not null && _cffCustomStrings is not null)
        {
            var name = Encoding.ASCII.GetBytes(glyphName);
            _cffGlyphNameSids.Add(checked((ushort)(391 + _cffCustomStrings.Count)));
            _cffCustomStrings.Add(name);
        }

        return _glyphs.Count - 1;
    }

    private string ReserveGeneratedGlyphName(int glyphId)
    {
        if (_reservedGeneratedGlyphNames is null)
        {
            _reservedGeneratedGlyphNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var names in new[] { _postCustomNames, _cffCustomStrings })
            {
                if (names is null)
                {
                    continue;
                }

                foreach (var name in names)
                {
                    // Generated names are at most 19 bytes, including an Int32 suffix.
                    if (name.Length is >= 3 and <= 32 &&
                        name[0] == 'g' && name[1] == 'i' && name[2] == 'd' &&
                        name.All(value => value <= 0x7f))
                    {
                        _reservedGeneratedGlyphNames.Add(Encoding.ASCII.GetString(name));
                    }
                }
            }
        }

        var baseName = $"gid{glyphId:D5}";
        var candidate = baseName;
        var suffix = 1;
        while (!_reservedGeneratedGlyphNames.Add(candidate))
        {
            candidate = $"{baseName}_{suffix++}";
        }

        return candidate;
    }

    /// <summary>Replaces a glyph's outline without changing its mappings or metrics.</summary>
    /// <param name="glyphId">The glyph ID to replace.</param>
    /// <param name="outline">The replacement outline.</param>
    /// <exception cref="NotSupportedException">The glyph has preserved GDEF carets or GPOS mark anchors.</exception>
    public void ReplaceGlyphOutline(int glyphId, GlyphOutline outline)
    {
        ArgumentNullException.ThrowIfNull(outline);
        ValidateGlyphId(glyphId);
        var glyph = _glyphs[glyphId];
        if (!ReferenceEquals(glyph.Outline, outline))
        {
            if (_caretProtectedGlyphs?.Contains(glyphId) == true)
            {
                throw new NotSupportedException("The glyph outline cannot be changed while preserving its GDEF ligature carets.");
            }

            if (_gdefAttachProtectedGlyphs?.Contains(glyphId) == true)
            {
                throw new NotSupportedException("The glyph outline cannot be changed while preserving its GDEF attachment points.");
            }

            if (_gposAnchorGlyphs?.Contains(glyphId) == true)
            {
                throw new NotSupportedException("The glyph outline cannot be changed while preserving its GPOS mark anchors.");
            }
        }

        _glyphs[glyphId] = glyph with { Outline = outline };
    }

    /// <summary>Replaces a glyph's horizontal metrics.</summary>
    /// <param name="glyphId">The glyph ID to update.</param>
    /// <param name="advanceWidth">The horizontal advance.</param>
    /// <param name="leftSideBearing">The horizontal left side bearing.</param>
    /// <exception cref="NotSupportedException">The glyph has preserved GDEF carets or GPOS mark anchors.</exception>
    /// <remarks>
    /// 两种输出渲染位置一致：<see cref="BuildTrueType"/> 对源 TrueType（或新建）字形原样写入
    /// <c>hmtx</c> lsb（静态 TrueType 允许 lsb 不等于 xMin，差值是 pp1 = xMin - lsb）；
    /// 对 CFF 来源字形，左边距相对于导入时的修改量决定两种输出的渲染位置。
    /// TrueType 的 lsb 为转换后的 <c>glyf</c> xMin 加上该修改量，可能不同于传入值，
    /// 因为 TrueType 的 xMin 包含控点。CFF 输出保留传入的 lsb。
    /// 非 CFF 来源生成 CFF 时按 TrueType 转换后的 xMin 平移。若 TrueType 的 lsb 与
    /// xMin 不符且 <c>head.flags</c> bit 1 置位，输出会清掉该位。
    /// </remarks>
    public void SetGlyphMetrics(int glyphId, ushort advanceWidth, short leftSideBearing)
    {
        ValidateGlyphId(glyphId);
        var glyph = _glyphs[glyphId];
        var metrics = new GlyphMetrics(advanceWidth, leftSideBearing);
        if (glyph.Metrics != metrics && _caretProtectedGlyphs?.Contains(glyphId) == true)
        {
            throw new NotSupportedException("The glyph metrics cannot be changed while preserving its GDEF ligature carets.");
        }

        if (glyph.Metrics != metrics && _gdefAttachProtectedGlyphs?.Contains(glyphId) == true)
        {
            throw new NotSupportedException("The glyph metrics cannot be changed while preserving its GDEF attachment points.");
        }

        if (glyph.Metrics != metrics && _gposAnchorGlyphs?.Contains(glyphId) == true)
        {
            throw new NotSupportedException("The glyph metrics cannot be changed while preserving its GPOS mark anchors.");
        }

        _glyphs[glyphId] = glyph with { Metrics = metrics };
    }

    /// <summary>Removes a glyph and its character mappings, shifting later glyph IDs down.</summary>
    /// <param name="glyphId">The glyph ID to remove.</param>
    /// <exception cref="ArgumentException">Glyph zero, the required .notdef glyph, cannot be removed.</exception>
    /// <exception cref="NotSupportedException">A preserved table requires a stable glyph order.</exception>
    public void RemoveGlyph(int glyphId)
    {
        ValidateGlyphId(glyphId);
        if (glyphId == 0)
        {
            throw new ArgumentException("The .notdef glyph cannot be removed.", nameof(glyphId));
        }

        var glyphIndexedTable = _passthroughTables.FirstOrDefault(table => table.Tag is "GDEF" or "GPOS" or "GSUB" or "kern");
        if (glyphIndexedTable is not null)
        {
            throw new NotSupportedException($"Removing glyphs cannot preserve the source {glyphIndexedTable.Tag} table.");
        }

        _glyphs.RemoveAt(glyphId);
        _postGlyphNameIndices?.RemoveAt(glyphId);
        _cffGlyphNameSids?.RemoveAt(glyphId);
        foreach (var codePoint in _characterMappings.Keys.ToArray())
        {
            var mappedGlyph = _characterMappings[codePoint];
            if (mappedGlyph == glyphId)
            {
                _characterMappings.Remove(codePoint);
            }
            else if (mappedGlyph > glyphId)
            {
                _characterMappings[codePoint] = mappedGlyph - 1;
            }
        }
    }

    /// <summary>Maps a Unicode scalar to a glyph other than .notdef.</summary>
    /// <param name="codePoint">The Unicode scalar value.</param>
    /// <param name="glyphId">The glyph ID to map.</param>
    public void MapCharacter(int codePoint, int glyphId)
    {
        if (!Rune.IsValid(codePoint))
        {
            throw new ArgumentOutOfRangeException(nameof(codePoint), "A Unicode scalar value is required.");
        }

        ValidateGlyphId(glyphId);
        if (glyphId == 0)
        {
            throw new ArgumentException("Unicode characters cannot be mapped to .notdef.", nameof(glyphId));
        }

        _characterMappings[codePoint] = glyphId;
    }

    /// <summary>Removes the mapping for a Unicode scalar, if present.</summary>
    /// <param name="codePoint">The Unicode scalar value.</param>
    public void UnmapCharacter(int codePoint)
    {
        if (!Rune.IsValid(codePoint))
        {
            throw new ArgumentOutOfRangeException(nameof(codePoint), "A Unicode scalar value is required.");
        }

        _characterMappings.Remove(codePoint);
    }

    /// <summary>Changes the family name and updates derived full and PostScript names.</summary>
    /// <param name="familyName">The new Unicode family name.</param>
    public void RenameFamily(string familyName)
    {
        ValidateFamilyName(familyName);
        if (_opaqueNameRecords.Any(record =>
            (record.PlatformId == 0 || record.PlatformId == 3 && record.EncodingId is 0 or 1 or 10) &&
            record.NameId is 1 or 2 or 3 or 4 or 6 or 16 or 17 or 18))
        {
            throw new NotSupportedException("An undecodable Unicode name cannot be safely renamed.");
        }

        var subfamily = _nameRecords.FirstOrDefault(record => record.NameId == 2)?.Value ?? "Regular";
        var fullName = $"{familyName} {subfamily}";
        var postScriptName = ToPostScriptName(fullName);
        var previousPostScriptName = _nameRecords.FirstOrDefault(record => record.NameId == 6)?.Value;
        var previousUniqueId = _nameRecords.FirstOrDefault(record => record.NameId == 3)?.Value;
        var uniqueId = RewriteUniqueName(previousUniqueId, previousPostScriptName, postScriptName);
        var updated = _nameRecords.Select(record => record.NameId switch
        {
            1 => record with { Value = familyName },
            3 => uniqueId is null ? record : record with { Value = uniqueId },
            4 => record with { Value = fullName },
            6 => record with { Value = postScriptName },
            18 => record with { Value = fullName },
            16 => record with { Value = familyName },
            17 => record with { Value = subfamily },
            _ => record
        }).ToList();
        AddMissingName(updated, 1, familyName);
        AddMissingName(updated, 4, fullName);
        AddMissingName(updated, 6, postScriptName);
        FamilyName = familyName;
        _nameRecords = updated;
        // Macintosh（平台 1）记录在读取时按原始字节保留，改名后必须同步重写，
        // 否则同一份字体里 Windows 名称已是新家族、Mac 名称还是旧家族。
        _opaqueNameRecords = RenameOpaqueMacRomanRecords(
            familyName, subfamily, fullName, postScriptName, previousPostScriptName, uniqueId);
    }

    /// <summary>Changes the font's vertical metrics and OS/2 style classes.</summary>
    /// <param name="ascender">The horizontal and typographic ascender.</param>
    /// <param name="descender">The horizontal and typographic descender.</param>
    /// <param name="lineGap">The horizontal and typographic line gap.</param>
    /// <param name="weightClass">The OS/2 weight class from 1 to 1000.</param>
    /// <param name="widthClass">The OS/2 width class from 1 to 9.</param>
    public void SetFontMetrics(short ascender, short descender, short lineGap, ushort weightClass, ushort widthClass)
    {
        if (weightClass is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(weightClass));
        }

        if (widthClass is < 1 or > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(widthClass));
        }

        Ascender = ascender;
        Descender = descender;
        LineGap = lineGap;
        WeightClass = weightClass;
        WidthClass = widthClass;
    }

    /// <summary>Builds a new TrueType SFNT font from the edited outlines.</summary>
    /// <exception cref="InvalidOperationException">An outline cannot be represented within the TrueType limits.</exception>
    /// <exception cref="NotSupportedException">An outline contains an unsupported segment type.</exception>
    public SfntFont BuildTrueType() => BuildTrueTypeFont();

    /// <summary>Builds a TrueType font with a limit on aggregate outline generation work.</summary>
    /// <param name="maxGlyphWork">Maximum glyph, contour, segment and converted quadratic work units.</param>
    /// <exception cref="NotSupportedException">The work limit is exceeded or an outline is unsupported.</exception>
    /// <remarks>
    /// Each glyph (including .notdef), contour, input segment and converted quadratic costs one unit.
    /// This limit does not bound metadata processing, output size, total memory or execution time.
    /// </remarks>
    public SfntFont BuildTrueTypeWithWorkLimit(long maxGlyphWork)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxGlyphWork);
        var budget = new GlyphWorkBudget(maxGlyphWork);
        ReserveOutlineWork(budget);
        return BuildTrueTypeFont(budget);
    }

    /// <summary>Builds a new OpenType CFF1 font from the edited outlines.</summary>
    /// <exception cref="InvalidOperationException">A glyph exceeds the CFF1 Type 2 limits.</exception>
    /// <exception cref="NotSupportedException">An outline or source table, including GPOS point-index anchors, cannot be represented in CFF1.</exception>
    public SfntFont BuildOpenTypeCff() => BuildCffFont();

    /// <summary>Builds a CFF1 font with a limit on aggregate outline generation work.</summary>
    /// <param name="maxGlyphWork">Maximum glyph, contour, segment and converted quadratic work units.</param>
    /// <exception cref="NotSupportedException">The work limit is exceeded or the output, including GPOS point-index anchors, is unsupported.</exception>
    /// <remarks>
    /// Each glyph (including .notdef), contour, input segment and converted quadratic costs one unit.
    /// CFF-source glyphs do not require conversion; other glyphs are converted for positioning.
    /// This limit does not bound metadata processing, output size, total memory or execution time.
    /// </remarks>
    public SfntFont BuildOpenTypeCffWithWorkLimit(long maxGlyphWork)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxGlyphWork);
        var budget = new GlyphWorkBudget(maxGlyphWork);
        ReserveOutlineWork(budget);
        return BuildCffFont(budget);
    }

    private void ReserveOutlineWork(GlyphWorkBudget budget)
    {
        budget.Consume(_glyphs.Count);
        foreach (var glyph in _glyphs)
        {
            budget.Consume(glyph.Outline.Contours.Count);
            foreach (var contour in glyph.Outline.Contours)
            {
                budget.Consume(contour.Segments.Count);
            }
        }
    }

    private int ValidateGlyphId(int glyphId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(glyphId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(glyphId, _glyphs.Count);
        return glyphId;
    }

    private sealed record EditableGlyph(
        GlyphOutline Outline, GlyphMetrics Metrics, short? SourceCffLeftSideBearing = null,
        int? SourceTrueTypeGlyphId = null);
}
