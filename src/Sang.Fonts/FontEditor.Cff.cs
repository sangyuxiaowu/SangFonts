using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private const int CffDefaultWidth = 32768;

    private SfntFont BuildCffFont(GlyphWorkBudget? budget = null)
    {
        if (_hasGdefPointAnchors)
        {
            throw new NotSupportedException("CFF output cannot preserve GDEF attachment point indices.");
        }

        if (_hasGposPointAnchors)
        {
            throw new NotSupportedException("CFF output cannot preserve GPOS point-index anchors.");
        }

        if (_hasLinearThresholds)
        {
            throw new NotSupportedException("A TrueType LTSH table cannot be preserved in CFF output.");
        }

        if (_passthroughTables.Any(table => table.Tag == "kern"))
        {
            throw new NotSupportedException("A kern table cannot be preserved in OpenType CFF output.");
        }

        var maxp = new byte[6];
        WriteU32(maxp, 0, 0x00005000);
        WriteU16(maxp, 4, checked((ushort)_glyphs.Count));

        var plan = ComputeCffOutlinePlan(budget);
        var tables = BuildCommonTables(
            trueType: false, plan.Bounds, _glyphs.Select(glyph => glyph.Metrics).ToArray()).ToList();
        tables.Add(new FontTable("CFF ", BuildCffTable(plan.Offsets, plan.Bounds)));
        tables.Add(new FontTable("cmap", BuildCmap()));
        tables.Add(new FontTable("maxp", maxp));
        tables.AddRange(_passthroughTables);
        return SfntFont.Create(SfntContainerKind.OpenType, tables);
    }

    private (int[] Offsets, GlyphBounds? Bounds) ComputeCffOutlinePlan(GlyphWorkBudget? budget)
    {
        // CFF 的 charstring 坐标就是字形原点下的绝对位置，渲染器不会按 hmtx 的 lsb 平移；
        // TrueType 则按 pp1 = 头部 xMin - lsb 摆放，头部 xMin 取全部点（含控点）的下界。
        // CFF 来源的坐标本身就是渲染位置，只按左边距相对于导入值的变化平移。
        // 包围盒用未取整的点范围，避免向下取整后小于实际轮廓。
        var offsets = new int[_glyphs.Count];
        var compositePlan = CreateCompositePlan(rejectReservedFlags: false);
        var xMin = double.MaxValue;
        var yMin = double.MaxValue;
        var xMax = double.MinValue;
        var yMax = double.MinValue;
        var any = false;
        for (var glyphId = 0; glyphId < _glyphs.Count; glyphId++)
        {
            if (GetOutlinePointBounds(_glyphs[glyphId].Outline) is not { } bounds)
            {
                continue;
            }

            var glyph = _glyphs[glyphId];
            var offset = glyph.SourceCffLeftSideBearing is { } sourceBearing
                ? glyph.Metrics.LeftSideBearing - sourceBearing
                : compositePlan?.ShouldPreserve(glyph) == true
                    ? checked(glyph.Metrics.LeftSideBearing - compositePlan.GetMinimumX(glyph))
                    : GetCffOffsetForTrueTypeOutline(glyph, budget);
            offsets[glyphId] = offset;
            any = true;
            xMin = Math.Min(xMin, bounds.XMin + offset);
            yMin = Math.Min(yMin, bounds.YMin);
            xMax = Math.Max(xMax, bounds.XMax + offset);
            yMax = Math.Max(yMax, bounds.YMax);
        }

        return (offsets, any ? new GlyphBounds(xMin, yMin, xMax, yMax) : null);
    }

    private static int GetCffOffsetForTrueTypeOutline(EditableGlyph glyph, GlyphWorkBudget? budget)
    {
        var bounds = GetTrueTypePointBounds(glyph.Outline, budget);
        return bounds is { } value
            ? checked(glyph.Metrics.LeftSideBearing - value.MinX)
            : 0;
    }

    private static GlyphBounds? GetOutlinePointBounds(GlyphOutline outline)
    {
        var xMin = double.MaxValue;
        var yMin = double.MaxValue;
        var xMax = double.MinValue;
        var yMax = double.MinValue;
        var any = false;
        void Include(FontPoint point)
        {
            any = true;
            xMin = Math.Min(xMin, point.X);
            yMin = Math.Min(yMin, point.Y);
            xMax = Math.Max(xMax, point.X);
            yMax = Math.Max(yMax, point.Y);
        }

        foreach (var contour in outline.Contours)
        {
            Include(contour.Start);
            foreach (var segment in contour.Segments)
            {
                switch (segment)
                {
                    case LineSegment line:
                        Include(line.End);
                        break;
                    case QuadraticSegment quadratic:
                        Include(quadratic.Control);
                        Include(quadratic.End);
                        break;
                    case CubicSegment cubic:
                        Include(cubic.Control1);
                        Include(cubic.Control2);
                        Include(cubic.End);
                        break;
                    default:
                        throw new NotSupportedException(
                            $"Unsupported outline segment type: {segment.GetType().Name}.");
                }
            }
        }

        return any ? new GlyphBounds(xMin, yMin, xMax, yMax) : null;
    }

    private byte[] BuildCffTable(int[] offsets, GlyphBounds? fontBounds)
    {
        var glyphNameSids = _cffGlyphNameSids?.ToArray();
        var customStrings = _cffCustomStrings?.Select(value => value.ToArray()).ToArray();
        if (glyphNameSids is null || customStrings is null)
        {
            var glyphNames = PostGlyphNames.Read(BuildPostTable(), _glyphs.Count);
            if (glyphNames[0] != ".notdef")
            {
                throw new NotSupportedException("CFF output requires glyph zero to be named .notdef.");
            }

            customStrings = glyphNames.Skip(1)
                .Select(name => Encoding.ASCII.GetBytes(name
                    ?? throw new InvalidOperationException("A glyph name is missing from the post table.")))
                .ToArray();
            if (customStrings.Length > ushort.MaxValue - 390)
            {
                throw new InvalidOperationException("The CFF charset cannot name every glyph in this font.");
            }

            glyphNameSids = Enumerable.Range(0, _glyphs.Count)
                .Select(glyphId => glyphId == 0 ? (ushort)0 : checked((ushort)(390 + glyphId))).ToArray();
        }

        var postScriptName = ToPostScriptName(
            _nameRecords.FirstOrDefault(record => record.NameId == 6)?.Value ?? $"{FamilyName}-Regular");
        var nameIndex = BuildCffIndex([Encoding.ASCII.GetBytes(postScriptName)]);
        var stringIndex = BuildCffIndex(customStrings);
        var globalSubrIndex = BuildCffIndex([]);
        var charset = BuildCffCharset(glyphNameSids);
        var charStrings = _glyphs.Select((glyph, glyphId) =>
                BuildType2CharString(
                    glyph.Outline,
                    glyph.Metrics.AdvanceWidth - CffDefaultWidth,
                    offsets[glyphId]))
            .ToArray();
        var charStringsIndex = BuildCffIndex(charStrings);
        var privateDict = BuildCffPrivateDict();

        const int headerLength = 4;
        var topDictLength = BuildCffIndex([new byte[44]]).Length;
        var topDictOffset = checked(headerLength + nameIndex.Length);
        var stringOffset = checked(topDictOffset + topDictLength);
        var globalSubrOffset = checked(stringOffset + stringIndex.Length);
        var charsetOffset = checked(globalSubrOffset + globalSubrIndex.Length);
        var charStringsOffset = checked(charsetOffset + charset.Length);
        var privateOffset = checked(charStringsOffset + charStringsIndex.Length);
        var topDict = BuildTopDict(
            charsetOffset, charStringsOffset, privateDict.Length, privateOffset, fontBounds);
        var topDictIndex = BuildCffIndex([topDict]);
        if (topDictIndex.Length != topDictLength)
        {
            throw new InvalidOperationException("The CFF Top DICT offsets changed its encoded size.");
        }

        using var output = new MemoryStream();
        output.Write([1, 0, 4, 4]);
        output.Write(nameIndex);
        output.Write(topDictIndex);
        output.Write(stringIndex);
        output.Write(globalSubrIndex);
        output.Write(charset);
        output.Write(charStringsIndex);
        output.Write(privateDict);
        return output.ToArray();
    }

    private static byte[] BuildTopDict(
        int charsetOffset, int charStringsOffset, int privateSize, int privateOffset, GlyphBounds? bounds)
    {
        var data = new List<byte>(44);
        var fontBounds = bounds is { } value
            ? new[]
            {
                (int)Math.Floor(value.XMin), (int)Math.Floor(value.YMin),
                (int)Math.Ceiling(value.XMax), (int)Math.Ceiling(value.YMax)
            }
            : [0, 0, 0, 0];
        foreach (var coordinate in fontBounds)
        {
            AddDictInt32(data, coordinate);
        }

        data.Add(5);
        AddDictInt32(data, charsetOffset);
        data.Add(15);
        AddDictInt32(data, charStringsOffset);
        data.Add(17);
        AddDictInt32(data, privateSize);
        AddDictInt32(data, privateOffset);
        data.Add(18);
        return data.ToArray();
    }

    private static byte[] BuildCffPrivateDict()
    {
        var data = new List<byte>(12);
        AddDictInt32(data, CffDefaultWidth);
        data.Add(20);
        AddDictInt32(data, CffDefaultWidth);
        data.Add(21);
        return data.ToArray();
    }

    private static byte[] BuildCffCharset(ushort[] glyphNameSids)
    {
        var data = new byte[1 + (glyphNameSids.Length - 1) * 2];
        data[0] = 0;
        for (var glyphId = 1; glyphId < glyphNameSids.Length; glyphId++)
        {
            WriteU16(data, 1 + (glyphId - 1) * 2, glyphNameSids[glyphId]);
        }

        return data;
    }

    private static byte[] BuildCffIndex(byte[][] objects)
    {
        if (objects.Length > ushort.MaxValue)
        {
            throw new InvalidOperationException("A CFF INDEX cannot contain more than 65535 objects.");
        }

        if (objects.Length == 0)
        {
            return [0, 0];
        }

        var dataLength = objects.Sum(value => (long)value.Length);
        var maximumOffset = dataLength + 1;
        var offsetSize = maximumOffset <= byte.MaxValue ? 1 :
            maximumOffset <= ushort.MaxValue ? 2 :
            maximumOffset <= 0xFFFFFF ? 3 : 4;
        if (maximumOffset > uint.MaxValue)
        {
            throw new InvalidOperationException("A CFF INDEX exceeds the 32-bit offset range.");
        }

        var headerLength = 3 + (objects.Length + 1) * offsetSize;
        var result = new byte[checked(headerLength + (int)dataLength)];
        WriteU16(result, 0, checked((ushort)objects.Length));
        result[2] = (byte)offsetSize;
        var offset = 1u;
        for (var index = 0; index <= objects.Length; index++)
        {
            WriteOffset(result.AsSpan(3 + index * offsetSize, offsetSize), offset);
            if (index < objects.Length)
            {
                offset += checked((uint)objects[index].Length);
            }
        }

        var dataOffset = headerLength;
        foreach (var item in objects)
        {
            item.CopyTo(result, dataOffset);
            dataOffset += item.Length;
        }

        return result;
    }

    private static void AddDictInt32(List<byte> output, int value)
    {
        output.Add(29);
        AddI32(output, value);
    }

    private static void AddI32(List<byte> output, int value)
    {
        Span<byte> data = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(data, value);
        output.AddRange(data.ToArray());
    }

    private static void WriteOffset(Span<byte> destination, uint offset)
    {
        for (var index = destination.Length - 1; index >= 0; index--)
        {
            destination[index] = (byte)offset;
            offset >>= 8;
        }
    }
}
