using System.Security.Cryptography;
using System.Text;

namespace Sang.Fonts;

public sealed partial class FontEditor
{
    /// <summary>Creates an editable copy of a supported static TrueType or CFF1 font.</summary>
    /// <param name="font">The source SFNT font.</param>
    /// <returns>An editable font with expanded composite glyphs.</returns>
    /// <exception cref="InvalidDataException">A required source table is malformed.</exception>
    /// <exception cref="NotSupportedException">The source contains features or tables that cannot be preserved.</exception>
    /// <remarks>
    /// The digital signature (<c>DSIG</c>) is accepted but not written back: any glyph or metric change
    /// invalidates it, so preserving it would only produce a broken signature. The grid-fitting
    /// <c>gasp</c>, supported static <c>GSUB</c> and <c>GPOS</c> 1.0, and <c>GDEF</c>
    /// 1.0 and 1.2 tables are copied verbatim. GDEF supports glyph classes, mark glyph sets,
    /// attachment point lists, and coordinate-based ligature carets with optional device
    /// adjustments. Glyphs referenced by non-empty attachment lists or carets cannot have their
    /// outlines or metrics changed.
    /// GPOS supports single and pair positioning, mark attachment lookups 4/5/6 with anchor
    /// formats 1/2/3, and glyph-, class- or coverage-based contexts that invoke single or pair
    /// lookups. Extensions and GDEF mark filtering sets are supported; variation values are not.
    /// Glyphs referenced by non-empty mark anchors cannot have their outlines or metrics changed.
    /// GDEF attachment and format 2 anchor point indices are validated against TrueType outlines
    /// and prevent CFF output.
    /// Fonts with these layout tables may append glyphs but cannot remove them; appended glyphs have default class 0
    /// and may therefore participate in existing class-based pair positioning.
    /// A supported TrueType <c>LTSH</c> table is rebuilt for unhinted glyphs;
    /// such a source cannot be converted to CFF.
    /// TrueType output preserves unchanged composite structures and their component point order.
    /// If a component's outline or metrics change, or it is removed, dependent composites are
    /// rebuilt from their imported expanded outlines. Reserved component flags cannot be preserved.
    /// </remarks>
    public static FontEditor From(SfntFont font) =>
        FromCore(font, null, FontNames.DefaultMaxReferencedStringBytes, int.MaxValue);

    /// <summary>Creates an editable font with an explicit additional-table policy.</summary>
    /// <param name="font">The source SFNT font.</param>
    /// <param name="tablePolicy">How to handle the documented additional tables.</param>
    /// <returns>An editable font; discarded tables are listed in <see cref="DroppedTables"/>.</returns>
    /// <remarks>Dropping tables is lossy and may change rendering, including grid fitting and dropout control.
    /// <see cref="FontEditorTablePolicy.Drop"/> additionally accepts TrueType fonts with glyph instructions,
    /// discards them, and reports <see cref="HintingRemoved"/>; CFF hint operators are still rejected.</remarks>
    public static FontEditor FromWithTablePolicy(SfntFont font, FontEditorTablePolicy tablePolicy) =>
        FromCore(font, null, FontNames.DefaultMaxReferencedStringBytes, int.MaxValue, tablePolicy);

    /// <summary>Creates an editable font with a limit on total glyph outline work.</summary>
    /// <param name="font">The source SFNT font.</param>
    /// <param name="maxGlyphWork">Maximum aggregate outline work units across all glyphs.</param>
    /// <returns>An editable font with expanded composite glyphs.</returns>
    /// <exception cref="NotSupportedException">The work limit is exceeded or the source cannot be preserved.</exception>
    /// <remarks>
    /// TrueType units count glyph node visits and expanded point processing; CFF units count Type 2
    /// numbers and operators, including subroutines. This is not a total memory or time limit.
    /// </remarks>
    public static FontEditor From(SfntFont font, long maxGlyphWork)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxGlyphWork);
        return FromCore(font, new GlyphWorkBudget(maxGlyphWork), FontNames.DefaultMaxReferencedStringBytes, int.MaxValue);
    }

    /// <summary>Creates an editable font with glyph-work and name-string resource limits.</summary>
    /// <param name="font">The source SFNT font.</param>
    /// <param name="maxGlyphWork">Maximum aggregate outline work units across all glyphs.</param>
    /// <param name="maxReferencedNameBytes">Maximum sum of name and language-tag byte lengths.</param>
    /// <returns>An editable font with expanded composite glyphs.</returns>
    /// <exception cref="NotSupportedException">A resource limit is exceeded or the source cannot be preserved.</exception>
    public static FontEditor From(SfntFont font, long maxGlyphWork, int maxReferencedNameBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxGlyphWork);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxReferencedNameBytes);
        return FromCore(font, new GlyphWorkBudget(maxGlyphWork), maxReferencedNameBytes, int.MaxValue);
    }

    /// <summary>Creates an editable font with glyph-work, name-string, and character-mapping limits.</summary>
    /// <param name="font">The source SFNT font.</param>
    /// <param name="maxGlyphWork">Maximum aggregate outline work units across all glyphs.</param>
    /// <param name="maxReferencedNameBytes">Maximum sum of name and language-tag byte lengths.</param>
    /// <param name="maxCharacterMappings">Maximum number of nonzero mappings imported from the selected character map.</param>
    /// <returns>An editable font with expanded composite glyphs.</returns>
    /// <exception cref="NotSupportedException">A resource limit is exceeded or the source cannot be preserved.</exception>
    /// <remarks>The character-mapping limit applies only during import, not to subsequent edits.</remarks>
    public static FontEditor From(SfntFont font, long maxGlyphWork, int maxReferencedNameBytes, int maxCharacterMappings)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxGlyphWork);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxReferencedNameBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCharacterMappings);
        return FromCore(font, new GlyphWorkBudget(maxGlyphWork), maxReferencedNameBytes, maxCharacterMappings);
    }

    /// <summary>Creates an editable font with resource limits and an explicit additional-table policy.</summary>
    /// <param name="font">The source SFNT font.</param>
    /// <param name="maxGlyphWork">Maximum aggregate outline work units across all glyphs.</param>
    /// <param name="maxReferencedNameBytes">Maximum sum of name and language-tag byte lengths.</param>
    /// <param name="maxCharacterMappings">Maximum number of imported nonzero character mappings.</param>
    /// <param name="tablePolicy">How to handle the documented additional tables.</param>
    /// <returns>An editable font; discarded tables are listed in <see cref="DroppedTables"/>.</returns>
    public static FontEditor From(
        SfntFont font, long maxGlyphWork, int maxReferencedNameBytes, int maxCharacterMappings,
        FontEditorTablePolicy tablePolicy)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxGlyphWork);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxReferencedNameBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCharacterMappings);
        return FromCore(font, new GlyphWorkBudget(maxGlyphWork), maxReferencedNameBytes, maxCharacterMappings, tablePolicy);
    }

    private static FontEditor FromCore(
        SfntFont font, GlyphWorkBudget? aggregateBudget, int maxReferencedNameBytes, int maxCharacterMappings,
        FontEditorTablePolicy tablePolicy = FontEditorTablePolicy.Reject)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (tablePolicy is not (FontEditorTablePolicy.Reject or FontEditorTablePolicy.Preserve or FontEditorTablePolicy.Drop))
        {
            throw new ArgumentOutOfRangeException(nameof(tablePolicy));
        }

        var allowedTags = font.OutlineKind switch
        {
            GlyphOutlineKind.TrueType =>
                new HashSet<string>(["DSIG", "GDEF", "GPOS", "GSUB", "LTSH", "OS/2", "cmap", "gasp", "glyf", "head", "hhea", "hmtx", "loca", "maxp", "name", "post"], StringComparer.Ordinal),
            GlyphOutlineKind.Cff =>
                new HashSet<string>(["CFF ", "DSIG", "GDEF", "GPOS", "GSUB", "OS/2", "cmap", "gasp", "head", "hhea", "hmtx", "maxp", "name", "post"], StringComparer.Ordinal),
            _ => throw new NotSupportedException("Only static TrueType and CFF1 fonts can be edited.")
        };
        if (tablePolicy is not FontEditorTablePolicy.Reject)
        {
            allowedTags.Add("kern");
        }

        var droppableTags = new HashSet<string>(
            ["VDMX", "hdmx", "EBDT", "EBLC", "meta", "cvt ", "fpgm", "prep"], StringComparer.Ordinal);
        if (tablePolicy == FontEditorTablePolicy.Drop)
        {
            allowedTags.UnionWith(droppableTags);
        }

        var unsupportedTag = font.TableTags.FirstOrDefault(tag => !allowedTags.Contains(tag));
        if (unsupportedTag is not null)
        {
            throw new NotSupportedException(
                $"The '{unsupportedTag}' table cannot be safely preserved while editing glyphs.");
        }

        var droppedTables = font.TableTags.Where(tag =>
            tag == "DSIG" || tablePolicy == FontEditorTablePolicy.Drop && droppableTags.Contains(tag)).ToList();
        var info = FontInfo.Read(font, maxReferencedNameBytes, maxCharacterMappings, out var cffStrings);
        if (info.Characters.HasSymbolRecord)
        {
            throw new NotSupportedException("Windows symbol character maps cannot be preserved while editing.");
        }

        var headTable = font.GetTable("head").Span;
        var hasLinearThresholds = font.TryGetTable("LTSH", out var ltsh);
        var linearThresholdsFlagged = (ReadUInt16(headTable, 16) & 0x0010) != 0;
        if (hasLinearThresholds)
        {
            ValidateLinearThresholds(
                ltsh.Span, headTable, info.Metrics.GlyphCount,
                tablePolicy == FontEditorTablePolicy.Drop);
        }

        var passthroughTables = new List<FontTable>();
        HashSet<int>? caretProtectedGlyphs = null;
        HashSet<int>? gdefAttachProtectedGlyphs = null;
        List<(int GlyphId, int PointIndex)> gdefPointIndexReferences = [];
        HashSet<int>? gposAnchorGlyphs = null;
        List<(int GlyphId, int PointIndex)> gposPointIndexReferences = [];
        int? markGlyphSetCount = null;
        foreach (var tag in new[] { "gasp", "GDEF", "GPOS", "GSUB", "kern" })
        {
            if (font.TryGetTable(tag, out var table))
            {
                if (tag == "GDEF")
                {
                    caretProtectedGlyphs = ValidateStaticGdef(
                        table.Span, info.Metrics.GlyphCount, out markGlyphSetCount,
                        out gdefAttachProtectedGlyphs, out gdefPointIndexReferences);
                }
                else if (tag == "GPOS")
                {
                    gposAnchorGlyphs = ValidateStaticGpos(
                        table.Span, info.Metrics.GlyphCount, font.TryGetTable("GDEF", out _),
                        markGlyphSetCount, out gposPointIndexReferences);
                }
                else if (tag == "GSUB")
                {
                    ValidateStaticGsub(table.Span);
                }
                else if (tag == "kern")
                {
                    if (font.OutlineKind != GlyphOutlineKind.TrueType)
                    {
                        throw new NotSupportedException("OpenType CFF fonts cannot preserve a kern table.");
                    }

                    ValidateKern(table.Span, info.Metrics.GlyphCount);
                }

                passthroughTables.Add(new FontTable(tag, table.ToArray()));
            }
        }
        var pointIndexReferences = new List<(int GlyphId, int PointIndex)>(gdefPointIndexReferences);
        pointIndexReferences.AddRange(gposPointIndexReferences);
        if (pointIndexReferences.Count != 0 && font.OutlineKind != GlyphOutlineKind.TrueType)
        {
            throw new NotSupportedException("GDEF attachment points and GPOS point-index anchors require TrueType outlines.");
        }

        var (names, opaqueNames, languageTags) = ReadEditableNames(font, info.Names);
        var (cffGlyphNameSids, cffCustomStrings) = ReadCffNames(cffStrings);
        var familyName = names.FirstOrDefault(name => name.NameId == 1)?.Value
            ?? throw new InvalidDataException("The font has no Unicode family name.");
        ValidateFamilyName(familyName);
        var postVersion = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(font.GetTable("post").Span);
        var legacyPost = postVersion is 0x00010000 or 0x00025000;
        if (legacyPost && font.OutlineKind != GlyphOutlineKind.TrueType ||
            !legacyPost && info.Post.Format is not (2 or 3))
        {
            throw new NotSupportedException("The post table format cannot be safely edited.");
        }

        (List<ushort>? postIndices, List<byte[]>? postCustomNames) = legacyPost
            ? (null, null)
            : ReadPostGlyphNames(font, info.Metrics.GlyphCount, info.Post.Format);
        if (postIndices is null)
        {
            if (legacyPost && info.Glyphs[0].Name != ".notdef")
            {
                throw new NotSupportedException("The post table must name glyph zero .notdef.");
            }

            (postIndices, postCustomNames) = CreatePostGlyphNames(info.Glyphs);
        }

        var editor = new FontEditor(info.Metrics.UnitsPerEm, familyName,
            info.Metrics.Ascender, info.Metrics.Descender, info.Metrics.LineGap,
            info.Os2.WeightClass, info.Os2.WidthClass,
            font.GetTable("head").ToArray(), font.GetTable("hhea").ToArray(),
            font.GetTable("OS/2").ToArray(), font.GetTable("post").ToArray(), names, opaqueNames,
            postIndices, postCustomNames, cffGlyphNameSids, cffCustomStrings, passthroughTables,
            hasLinearThresholds, languageTags, droppedTables);
        editor._caretProtectedGlyphs = caretProtectedGlyphs;
        editor._gdefAttachProtectedGlyphs = gdefAttachProtectedGlyphs;
        editor._gposAnchorGlyphs = gposAnchorGlyphs;
        editor._hasGdefPointAnchors = gdefPointIndexReferences.Count != 0;
        editor._hasGposPointAnchors = gposPointIndexReferences.Count != 0;
        editor._glyphs.Clear();

        TrueTypeGlyphReader? trueTypeReader = null;
        CffGlyphReader? cffReader = null;
        Func<int, (GlyphOutline Outline, int? PointCount)> outlineReader = font.OutlineKind switch
        {
            GlyphOutlineKind.TrueType => glyphId =>
            {
                var result = (trueTypeReader ??= new TrueTypeGlyphReader(font))
                    .ReadGlyphWithPointCount(glyphId, aggregateBudget);
                return (result.Outline, result.PointCount);
            },
            GlyphOutlineKind.Cff => glyphId =>
                ((cffReader ??= new CffGlyphReader(font, cffStrings ??
                    throw new InvalidOperationException("CFF data was not read.")))
                    .ReadGlyph(glyphId, aggregateBudget), null),
            _ => throw new NotSupportedException()
        };
        var pointReferencesByGlyph = pointIndexReferences
            .GroupBy(reference => reference.GlyphId)
            .ToDictionary(group => group.Key, group => group.Select(reference => reference.PointIndex).ToArray());
        for (var glyphId = 0; glyphId < info.Metrics.GlyphCount; glyphId++)
        {
            var metrics = info.Metrics.GetGlyphMetrics(glyphId);
            var (outline, pointCount) = outlineReader(glyphId);
            if (pointReferencesByGlyph.TryGetValue(glyphId, out var pointIndices) &&
                (pointCount is null || pointIndices.Any(pointIndex => pointIndex >= pointCount)))
            {
                throw new InvalidDataException("A layout attachment references a point outside its glyph outline.");
            }

            editor._glyphs.Add(new EditableGlyph(
                outline,
                metrics,
                font.OutlineKind == GlyphOutlineKind.Cff ? metrics.LeftSideBearing : null,
                font.OutlineKind == GlyphOutlineKind.TrueType ? glyphId : null));
        }

        if (trueTypeReader is not null)
        {
            editor.CaptureTrueTypeGlyphs(trueTypeReader);
        }

        var hintingRemoved = false;
        if (trueTypeReader?.HasInstructions == true || cffReader?.HasHints == true)
        {
            // Drop 档本来就以有损为前提：轮廓重建后不写任何指令，与其整字体拒绝，
            // 不如明确丢弃提示并如实上报。CFF 的 hint 算子属于另一套语义，暂不放行。
            if (tablePolicy == FontEditorTablePolicy.Drop && font.OutlineKind == GlyphOutlineKind.TrueType)
            {
                hintingRemoved = true;
            }
            else
            {
                throw new NotSupportedException("Glyph hint instructions cannot be preserved while editing outlines.");
            }
        }

        editor._hintingRemoved = hintingRemoved;

        if (hasLinearThresholds && (hintingRemoved || tablePolicy == FontEditorTablePolicy.Drop && !linearThresholdsFlagged))
        {
            // 阈值表按「有提示」才有意义；提示被丢弃或 head 从未声明提示，输出不再写这张表。
            hasLinearThresholds = false;
            editor._hasLinearThresholds = false;
            droppedTables.Add("LTSH");
        }

        foreach (var (codePoint, glyphId) in info.Characters.Mappings)
        {
            editor._characterMappings.Add(codePoint, glyphId);
        }

        return editor;
    }

    private static void ValidateLinearThresholds(
        ReadOnlySpan<byte> table, ReadOnlySpan<byte> head, int glyphCount, bool allowMissingHintFlag)
    {
        if (table.Length < 4)
        {
            throw new InvalidDataException("The LTSH table is truncated.");
        }

        if (ReadUInt16(table, 0) != 0)
        {
            throw new NotSupportedException("Only LTSH version 0 can be rebuilt.");
        }

        if (ReadUInt16(table, 2) != glyphCount || table.Length < 4 + glyphCount)
        {
            throw new InvalidDataException("The LTSH glyph count or threshold array is invalid.");
        }

        if (table.Length != 4 + glyphCount ||
            (ReadUInt16(head, 16) & 0x0010) == 0 && !allowMissingHintFlag)
        {
            throw new NotSupportedException("The LTSH table cannot be safely rebuilt.");
        }
    }

    private static void ValidateKern(ReadOnlySpan<byte> table, int glyphCount)
    {
        if (table.Length < 4)
        {
            throw new InvalidDataException("The kern header is truncated.");
        }

        if (ReadUInt16(table, 0) != 0)
        {
            throw new NotSupportedException("Only OpenType kern version 0 is supported.");
        }

        var count = ReadUInt16(table, 2);
        if (count == 0)
        {
            throw new InvalidDataException("The kern table has no subtables.");
        }

        var offset = 4;
        for (var index = 0; index < count; index++)
        {
            if (table.Length - offset < 6)
            {
                throw new InvalidDataException("A kern subtable header is truncated.");
            }

            var version = ReadUInt16(table, offset);
            var length = ReadUInt16(table, offset + 2);
            var coverage = ReadUInt16(table, offset + 4);
            if (length < 6 || length > table.Length - offset)
            {
                throw new InvalidDataException("A kern subtable length is invalid.");
            }

            if (version != 0 || (coverage & 0xFFF0) != 0)
            {
                throw new NotSupportedException("Only OpenType kern format 0 subtables are supported.");
            }

            if (length < 14)
            {
                throw new InvalidDataException("A kern format 0 subtable is truncated.");
            }

            var pairs = ReadUInt16(table, offset + 6);
            if (14 + pairs * 6 > length)
            {
                throw new InvalidDataException("The kern pair list is truncated.");
            }

            uint? previous = null;
            for (var pair = 0; pair < pairs; pair++)
            {
                var pairOffset = offset + 14 + pair * 6;
                var left = ReadUInt16(table, pairOffset);
                var right = ReadUInt16(table, pairOffset + 2);
                var key = ((uint)left << 16) | right;
                if (left >= glyphCount || right >= glyphCount || previous is { } prior && key <= prior)
                {
                    throw new InvalidDataException("The kern pairs have invalid glyph IDs or order.");
                }

                previous = key;
            }

            offset += length;
        }
    }

    private static void ValidateStaticGsub(ReadOnlySpan<byte> data)
    {
        static ushort ReadU16(ReadOnlySpan<byte> bytes, long offset)
        {
            if (offset < 0 || offset > bytes.Length - 2)
            {
                throw new InvalidDataException("The GSUB lookup data is truncated.");
            }

            return System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(bytes[(int)offset..]);
        }

        if (data.Length < 10)
        {
            throw new InvalidDataException("The GSUB header is truncated.");
        }

        if (ReadU16(data, 0) != 1 || ReadU16(data, 2) != 0)
        {
            throw new NotSupportedException("Only static GSUB version 1.0 can be preserved.");
        }

        if (data.Length == 10 && ReadU16(data, 4) == 0 &&
            ReadU16(data, 6) == 0 && ReadU16(data, 8) == 0)
        {
            return;
        }

        var listOffset = ReadU16(data, 8);
        if (listOffset < 10)
        {
            throw new InvalidDataException("The GSUB lookup list offset is invalid.");
        }

        var lookupCount = ReadU16(data, listOffset);
        var visited = new HashSet<int>();
        var subtableCount = 0;
        for (var index = 0; index < lookupCount; index++)
        {
            var lookup = listOffset + ReadU16(data, listOffset + 2L + index * 2L);
            if (!visited.Add(lookup))
            {
                continue;
            }

            var type = ReadU16(data, lookup);
            var count = ReadU16(data, lookup + 4L);
            if (type is < 1 or > 8)
            {
                throw new NotSupportedException("The GSUB table contains an unsupported lookup type.");
            }

            subtableCount += count;
            if (subtableCount > 1_000_000)
            {
                throw new NotSupportedException("The GSUB table exceeds the lookup work limit.");
            }

            for (var sub = 0; sub < count; sub++)
            {
                var offset = lookup + ReadU16(data, lookup + 6L + sub * 2L);
                var format = ReadU16(data, offset);
                var actualType = type;
                if (type == 7)
                {
                    if (format != 1)
                    {
                        throw new NotSupportedException("The GSUB extension format is not supported.");
                    }

                    actualType = ReadU16(data, offset + 2L);
                    var high = ReadU16(data, offset + 4L);
                    var low = ReadU16(data, offset + 6L);
                    var target = offset + ((long)high << 16 | low);
                    format = ReadU16(data, target);
                }

                var maxFormat = actualType switch
                {
                    1 => 2,
                    2 or 3 or 4 or 8 => 1,
                    5 or 6 => 3,
                    _ => 0
                };
                if (format == 0 || format > maxFormat)
                {
                    throw new NotSupportedException("The GSUB table contains an unsupported substitution format.");
                }
            }
        }
    }

    private static void ValidateFamilyName(string familyName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
        if (familyName.Any(char.IsControl) ||
            Encoding.BigEndianUnicode.GetByteCount(familyName) > ushort.MaxValue - 128)
        {
            throw new ArgumentException("The family name contains invalid characters or is too long.", nameof(familyName));
        }
    }

    /// <summary>Tells whether a name ID identifies the font rather than describing it.</summary>
    /// <remarks>
    /// Family, subfamily, unique ID, version, PostScript and typographic names feed naming,
    /// lookup and file naming, so they stay single-line: a line break in them is a defect,
    /// while copyright, license, description and sample text are naturally multi-line.
    /// </remarks>
    private static bool IsNameIdentifier(ushort nameId) =>
        nameId is 1 or 2 or 3 or 4 or 5 or 6 or 16 or 17 or 18 or 20 or 21 or 22;

    private static string ToPostScriptName(string value)
    {
        var name = new string(value.Where(character =>
            character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-').ToArray());
        if (name.Length == 0)
        {
            name = "SangFont";
        }

        if (name.Length > 54)
        {
            var suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 4));
            name = $"{name[..54]}-{suffix}";
        }

        return name;
    }

    private static void AddMissingName(List<FontNameRecord> records, ushort nameId, string value)
    {
        if (!records.Any(record => record.NameId == nameId))
        {
            records.Add(new FontNameRecord(nameId, 3, 1, 0x0409, value));
        }
    }

    private static (List<FontNameRecord> Records, List<OpaqueNameRecord> Opaque, byte[][]? LanguageTags) ReadEditableNames(
        SfntFont font, FontNames names)
    {
        var table = font.GetTable("name").Span;
        if (names.Records.Any(record => record.Value.Any(character =>
                char.IsControl(character) &&
                (IsNameIdentifier(record.NameId) || !FontNames.IsAllowedNameControl(character)))))
        {
            throw new InvalidDataException(
                "A font name identifier contains control characters, or a descriptive name contains an unsupported one.");
        }

        var editableNames = names.Records
            .Where(record => record.PlatformId == 0 || record.PlatformId == 3 && record.EncodingId is 0 or 1 or 10)
            .ToList();
        var count = ReadUInt16(table, 2);
        var storageOffset = ReadUInt16(table, 4);
        byte[][]? languageTags = null;
        if (ReadUInt16(table, 0) == 1)
        {
            var tagOffset = 6 + count * 12;
            var tagCount = ReadUInt16(table, tagOffset);
            languageTags = new byte[tagCount][];
            for (var index = 0; index < tagCount; index++)
            {
                var tag = tagOffset + 2 + index * 4;
                var length = ReadUInt16(table, tag);
                var offset = storageOffset + ReadUInt16(table, tag + 2);
                languageTags[index] = table.Slice(offset, length).ToArray();
            }
        }

        var opaque = new List<OpaqueNameRecord>();
        var opaqueRecordCount = 0;
        var skippedRecords = names.Issues.Select(issue => issue.RecordIndex).ToHashSet();
        for (var index = 0; index < count; index++)
        {
            var offset = 6 + index * 12;
            var platform = ReadUInt16(table, offset);
            var encoding = ReadUInt16(table, offset + 2);
            var language = ReadUInt16(table, offset + 4);
            var nameId = ReadUInt16(table, offset + 6);
            var length = ReadUInt16(table, offset + 8);
            var stringOffset = storageOffset + ReadUInt16(table, offset + 10);
            var isDecoded = platform == 0 || platform == 3 && encoding is 0 or 1 or 10;
            if (isDecoded && !skippedRecords.Contains(index))
            {
                continue;
            }

            opaque.Add(new OpaqueNameRecord(
                platform, encoding, language, nameId, table.Slice(stringOffset, length).ToArray()));
            opaqueRecordCount++;
        }

        if (editableNames.Count + opaqueRecordCount != count)
        {
            throw new InvalidDataException("The name table records could not all be retained.");
        }

        return (editableNames, opaque, languageTags);
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset) =>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static (List<ushort>? Indices, List<byte[]>? CustomNames) ReadPostGlyphNames(
        SfntFont font, int glyphCount, double format)
    {
        var data = font.GetTable("post").Span;
        if (format == 3)
        {
            return (null, null);
        }

        if (format != 2 || data.Length < 34 || ReadUInt16(data, 32) != glyphCount)
        {
            throw new NotSupportedException("The post table glyph names cannot be safely preserved.");
        }

        var indices = new List<ushort>(glyphCount);
        ushort maxIndex = 0;
        for (var glyphId = 0; glyphId < glyphCount; glyphId++)
        {
            var nameIndex = ReadUInt16(data, 34 + glyphId * 2);
            indices.Add(nameIndex);
            maxIndex = Math.Max(maxIndex, nameIndex);
        }

        var customNameCount = maxIndex < 258 ? 0 : maxIndex - 257;
        var customNames = new List<byte[]>(customNameCount);
        var position = 34 + glyphCount * 2;
        for (var index = 0; index < customNameCount; index++)
        {
            if (position >= data.Length)
            {
                throw new InvalidDataException("The post table custom glyph names are truncated.");
            }

            var length = data[position++];
            if (length > data.Length - position)
            {
                throw new InvalidDataException("A post table glyph name is truncated.");
            }

            var name = data.Slice(position, length).ToArray();
            if (name.Any(value => value is < 0x21 or > 0x7E))
            {
                throw new InvalidDataException("A post table glyph name is not printable ASCII.");
            }

            customNames.Add(name);
            position += length;
        }

        return (indices, customNames);
    }

    private static (List<ushort> Indices, List<byte[]> CustomNames) CreatePostGlyphNames(
        IReadOnlyList<FontGlyphInfo> glyphs)
    {
        if (glyphs.Count > ushort.MaxValue - 256)
        {
            throw new NotSupportedException("The font has too many glyphs for 'post' format 2 names.");
        }

        var indices = new List<ushort>(glyphs.Count) { 0 };
        var customNames = new List<byte[]>(Math.Max(0, glyphs.Count - 1));
        for (var glyphId = 1; glyphId < glyphs.Count; glyphId++)
        {
            var name = glyphs[glyphId].Name ?? $"gid{glyphId:D5}";
            if (name.Length > byte.MaxValue || name.Any(character => character is < '!' or > '~'))
            {
                throw new NotSupportedException($"Glyph {glyphId} has a name that cannot be represented in 'post' format 2.");
            }

            customNames.Add(Encoding.ASCII.GetBytes(name));
            indices.Add(checked((ushort)(257 + customNames.Count)));
        }

        return (indices, customNames);
    }

    private static (List<ushort>? GlyphNameSids, List<byte[]>? CustomStrings) ReadCffNames(CffCharStrings? charStrings)
    {
        if (charStrings is null)
        {
            return (null, null);
        }

        if (!charStrings.HasCustomCharset)
        {
            throw new NotSupportedException("Predefined CFF charsets cannot be safely edited.");
        }

        return (charStrings.CopyGlyphNameSids().ToList(), charStrings.CopyCustomStrings().ToList());
    }

    private sealed record OpaqueNameRecord(
        ushort PlatformId, ushort EncodingId, ushort LanguageId, ushort NameId, byte[] Data);
}
