using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private FontTable[] BuildCommonTables(
        bool trueType,
        GlyphBounds? fontBounds,
        GlyphMetrics[] metrics,
        GlyphBounds?[]? glyphBounds = null)
    {
        return
        [
            new FontTable("head", BuildHead(trueType, fontBounds, metrics, glyphBounds)),
            new FontTable("hhea", BuildHhea(metrics, glyphBounds)),
            new FontTable("hmtx", BuildHmtx(metrics)),
            new FontTable("name", BuildNameTable()),
            new FontTable("OS/2", BuildOs2(metrics)),
            new FontTable("post", trueType ? BuildPostTable() : BuildCffPostTable())
        ];
    }

    private byte[] BuildCffPostTable()
    {
        var data = _postTemplate.AsSpan(0, 32).ToArray();
        WriteU32(data, 0, 0x00030000);
        return data;
    }

    private byte[] BuildHead(
        bool trueType, GlyphBounds? bounds, GlyphMetrics[] metrics, GlyphBounds?[]? glyphBounds)
    {
        var data = _headTemplate.ToArray();
        if (data.Length < 54)
        {
            throw new InvalidDataException("The source 'head' table is truncated.");
        }

        data.AsSpan(8, 4).Clear();
        if (_hintingRemoved)
        {
            // 输出不含任何指令，若继续声明 bit 4（指令可能改变 advance width），
            // 光栅化器会按「需要提示」处理这张字体，与实际内容矛盾。
            data[17] &= 0xEF;
        }

        if (trueType && (data[17] & 0x02) != 0 && BearingsViolateHeadFlag(metrics, glyphBounds))
        {
            // bit 1 只对 TrueType 有效：置位即声明每个字形的 pp1 为 0，也就是 lsb 必须
            // 等于 glyf 头部 xMin。若编辑后的 lsb 与之不符，必须清掉标志；否则声明与
            // 实际内容矛盾，按 pp1 = 0 定位的光栅化器会把字形摆错位置。
            data[17] &= 0xFD;
        }

        WriteI16(data, 36, BoundsMinimum(bounds?.XMin));
        WriteI16(data, 38, BoundsMinimum(bounds?.YMin));
        WriteI16(data, 40, BoundsMaximum(bounds?.XMax));
        WriteI16(data, 42, BoundsMaximum(bounds?.YMax));
        WriteI16(data, 50, trueType ? (short)1 : (short)0);
        return data;
    }

    private byte[] BuildHhea(GlyphMetrics[] glyphMetrics, GlyphBounds?[]? glyphBounds)
    {
        var data = _hheaTemplate.ToArray();
        if (data.Length < 36)
        {
            throw new InvalidDataException("The source 'hhea' table is truncated.");
        }

        WriteI16(data, 4, Ascender);
        WriteI16(data, 6, Descender);
        WriteI16(data, 8, LineGap);
        var advanceMax = glyphMetrics.Max(metric => metric.AdvanceWidth);
        var minBearing = int.MaxValue;
        var minRightBearing = int.MaxValue;
        var maxExtent = int.MinValue;
        for (var glyphId = 0; glyphId < glyphMetrics.Length; glyphId++)
        {
            // 与写入的每字形已舍入包围盒同源，避免 hhea 度量与 glyf 头部各算一套。
            var bounds = glyphBounds?[glyphId] ?? GlyphGeometry.GetBounds(_glyphs[glyphId].Outline);
            var width = bounds is { } value
                ? BoundsMaximum(value.XMax) - BoundsMinimum(value.XMin)
                : 0;
            var bearing = glyphMetrics[glyphId].LeftSideBearing;
            minBearing = Math.Min(minBearing, bearing);
            minRightBearing = Math.Min(minRightBearing, glyphMetrics[glyphId].AdvanceWidth - bearing - width);
            maxExtent = Math.Max(maxExtent, bearing + width);
        }

        WriteU16(data, 10, advanceMax);
        WriteI16(data, 12, CheckedInt16(minBearing));
        WriteI16(data, 14, CheckedInt16(minRightBearing));
        WriteI16(data, 16, CheckedInt16(maxExtent));
        WriteI16(data, 32, 0);
        WriteU16(data, 34, checked((ushort)GetNumberOfHMetrics(glyphMetrics)));
        return data;
    }

    private byte[] BuildHmtx(GlyphMetrics[] glyphMetrics)
    {
        var numberOfHMetrics = GetNumberOfHMetrics(glyphMetrics);
        var data = new byte[checked(numberOfHMetrics * 4 + (glyphMetrics.Length - numberOfHMetrics) * 2)];
        for (var index = 0; index < numberOfHMetrics; index++)
        {
            WriteU16(data, index * 4, glyphMetrics[index].AdvanceWidth);
            WriteI16(data, index * 4 + 2, glyphMetrics[index].LeftSideBearing);
        }

        for (var index = numberOfHMetrics; index < glyphMetrics.Length; index++)
        {
            WriteI16(data, numberOfHMetrics * 4 + (index - numberOfHMetrics) * 2,
                glyphMetrics[index].LeftSideBearing);
        }

        return data;
    }

    private byte[] BuildOs2(GlyphMetrics[] glyphMetrics)
    {
        var data = _os2Template.ToArray();
        if (data.Length < 78)
        {
            throw new InvalidDataException("The source 'OS/2' table is truncated.");
        }

        if (_codePageRanges is { } codePageRanges)
        {
            if (data.Length < 86)
            {
                Array.Resize(ref data, 86);
            }

            if (BinaryPrimitives.ReadUInt16BigEndian(data) == 0)
            {
                WriteU16(data, 0, 1);
            }

            WriteU32(data, 78, codePageRanges.Range1);
            WriteU32(data, 82, codePageRanges.Range2);
        }

        if (_fontSelectionFlags is { } fontSelectionFlags)
        {
            WriteU16(data, 62, fontSelectionFlags);
        }

        var nonzeroAdvances = glyphMetrics.Select(metric => (long)metric.AdvanceWidth)
            .Where(advance => advance != 0).ToArray();
        var average = nonzeroAdvances.Length == 0
            ? 0
            : (int)((nonzeroAdvances.Sum() + nonzeroAdvances.Length / 2) / nonzeroAdvances.Length);
        WriteI16(data, 2, (short)Math.Min(average, short.MaxValue));
        WriteU16(data, 4, WeightClass);
        WriteU16(data, 6, WidthClass);
        var unicodeRanges = BuildUnicodeRanges();
        for (var index = 0; index < unicodeRanges.Length; index++)
        {
            WriteU32(data, 42 + index * 4, unicodeRanges[index]);
        }

        var bmpCodePoints = _characterMappings.Keys.Where(codePoint => codePoint <= 0xFFFF).ToArray();
        WriteU16(data, 64, bmpCodePoints.Length == 0 ? ushort.MaxValue : (ushort)bmpCodePoints.Min());
        WriteU16(data, 66, bmpCodePoints.Length == 0 ? ushort.MaxValue : (ushort)bmpCodePoints.Max());
        WriteI16(data, 68, Ascender);
        WriteI16(data, 70, Descender);
        WriteI16(data, 72, LineGap);
        WriteU16(data, 74, checked((ushort)Math.Max(0, (int)Ascender)));
        WriteU16(data, 76, checked((ushort)Math.Max(0, -(int)Descender)));
        return data;
    }

    private static int GetNumberOfHMetrics(GlyphMetrics[] glyphMetrics)
    {
        var count = glyphMetrics.Length;
        while (count > 1 && glyphMetrics[count - 1].AdvanceWidth == glyphMetrics[count - 2].AdvanceWidth)
        {
            count--;
        }

        return count;
    }

    private GlyphBounds? GetFontBounds()
    {
        GlyphBounds? result = null;
        foreach (var glyph in _glyphs)
        {
            var bounds = GlyphGeometry.GetBounds(glyph.Outline);
            if (bounds is not { } current)
            {
                continue;
            }

            result = result is { } existing
                ? new GlyphBounds(
                    Math.Min(existing.XMin, current.XMin),
                    Math.Min(existing.YMin, current.YMin),
                    Math.Max(existing.XMax, current.XMax),
                    Math.Max(existing.YMax, current.YMax))
                : current;
        }

        return result;
    }

    private static byte[] CreateHeadTemplate(ushort unitsPerEm)
    {
        var data = new byte[54];
        WriteU32(data, 0, 0x00010000);
        WriteU32(data, 12, 0x5F0F3CF5);
        WriteU16(data, 18, unitsPerEm);
        WriteU64(data, 20, 0x000000007C25B080);
        WriteU64(data, 28, 0x000000007C25B080);
        WriteU16(data, 46, 8);
        WriteI16(data, 48, 2);
        WriteI16(data, 50, 1);
        return data;
    }

    private static byte[] CreateHheaTemplate()
    {
        var data = new byte[36];
        WriteU32(data, 0, 0x00010000);
        WriteI16(data, 18, 1);
        return data;
    }

    private static byte[] CreateOs2Template()
    {
        var data = new byte[78];
        WriteU16(data, 4, 400);
        WriteU16(data, 6, 5);
        Encoding.ASCII.GetBytes("SANG").CopyTo(data, 58);
        return data;
    }

    private static byte[] CreatePostTemplate()
    {
        var data = new byte[32];
        WriteU32(data, 0, 0x00030000);
        WriteI16(data, 8, -100);
        WriteI16(data, 10, 50);
        return data;
    }

    private static bool BearingsViolateHeadFlag(GlyphMetrics[] metrics, GlyphBounds?[]? glyphBounds)
    {
        if (glyphBounds is null)
        {
            return false;
        }

        for (var glyphId = 0; glyphId < glyphBounds.Length && glyphId < metrics.Length; glyphId++)
        {
            if (glyphBounds[glyphId] is { } bounds &&
                BoundsMinimum(bounds.XMin) != metrics[glyphId].LeftSideBearing)
            {
                return true;
            }
        }

        return false;
    }

    private static short BoundsMinimum(double? value) =>
        value is { } coordinate
            ? (short)Math.Clamp(Math.Floor(coordinate), short.MinValue, short.MaxValue)
            : (short)0;

    private static short BoundsMaximum(double? value) =>
        value is { } coordinate
            ? (short)Math.Clamp(Math.Ceiling(coordinate), short.MinValue, short.MaxValue)
            : (short)0;

    private static short CheckedInt16(int value) =>
        value is < short.MinValue or > short.MaxValue
            ? throw new InvalidOperationException("A generated font metric exceeds the signed 16-bit range.")
            : (short)value;

    private static void WriteU16(Span<byte> data, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(data[offset..], value);

    private static void WriteI16(Span<byte> data, int offset, short value) =>
        BinaryPrimitives.WriteInt16BigEndian(data[offset..], value);

    private static void WriteU32(Span<byte> data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(data[offset..], value);

    private static void WriteU64(Span<byte> data, int offset, ulong value) =>
        BinaryPrimitives.WriteUInt64BigEndian(data[offset..], value);
}
