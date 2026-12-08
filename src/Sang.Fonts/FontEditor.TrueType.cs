using System.Buffers.Binary;

namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private const double TrueTypeCurveError = 0.6;

    private SfntFont BuildTrueTypeFont(GlyphWorkBudget? budget = null)
    {
        var glyf = new List<byte>();
        var loca = new byte[checked((_glyphs.Count + 1) * 4)];
        var glyphBounds = new GlyphBounds?[_glyphs.Count];
        var metrics = new GlyphMetrics[_glyphs.Count];
        var maxPoints = 0;
        var maxContours = 0;
        var maxCompositePoints = 0;
        var maxCompositeContours = 0;
        var maxComponentElements = 0;
        var maxComponentDepth = 0;
        var compositePlan = CreateCompositePlan();
        for (var glyphId = 0; glyphId < _glyphs.Count; glyphId++)
        {
            var glyph = _glyphs[glyphId];
            EncodedGlyph encoded;
            if (compositePlan?.ShouldPreserve(glyph) == true)
            {
                var (data, stats) = compositePlan.Encode(glyph);
                if (stats.Points > ushort.MaxValue || stats.Contours > ushort.MaxValue ||
                    stats.Components > ushort.MaxValue || stats.Depth > ushort.MaxValue)
                {
                    throw new InvalidOperationException("A preserved TrueType glyph exceeds the maxp limits.");
                }

                var sourceBounds = stats.Points == 0 ? new PointBounds(0, 0, 0, 0) : new PointBounds(
                    BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(2)),
                    BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(4)),
                    BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(6)),
                    BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(8)));
                encoded = new EncodedGlyph(data, sourceBounds, stats.Points, stats.Contours);
                if (stats.Components != 0)
                {
                    maxCompositePoints = Math.Max(maxCompositePoints, stats.Points);
                    maxCompositeContours = Math.Max(maxCompositeContours, stats.Contours);
                    maxComponentElements = Math.Max(maxComponentElements, stats.Components);
                    maxComponentDepth = Math.Max(maxComponentDepth, stats.Depth);
                }
                else
                {
                    maxPoints = Math.Max(maxPoints, stats.Points);
                    maxContours = Math.Max(maxContours, stats.Contours);
                }
            }
            else
            {
                encoded = EncodeGlyph(glyph.Outline, budget);
                maxPoints = Math.Max(maxPoints, encoded.PointCount);
                maxContours = Math.Max(maxContours, encoded.ContourCount);
            }

            WriteU32(loca, glyphId * 4, checked((uint)glyf.Count));
            glyf.AddRange(encoded.Data);
            while ((glyf.Count & 3) != 0)
            {
                glyf.Add(0);
            }

            if (encoded.PointCount == 0)
            {
                // 无轮廓字形没有 bbox；左边距按输入的度量保留，与源字体一致。
                metrics[glyphId] = _glyphs[glyphId].Metrics;
                continue;
            }

            // 静态 TrueType 允许 hmtx.lsb 不等于 glyf 头部的 xMin：两者的差就是首个 phantom
            // 点 pp1 = xMin - lsb，只有 head.flags bit 1 置位时才要求相等。这里保留输入的
            // 左边距而不改写为 xMin，否则按 pp1 定位的渲染器（FreeType 实测）会把整字平移
            // 「lsb - xMin」个单位。头部 bbox 仍写实际几何，覆盖全部点（含二次控点）。
            var bounds = new GlyphBounds(
                encoded.Bounds.MinX, encoded.Bounds.MinY, encoded.Bounds.MaxX, encoded.Bounds.MaxY);
            glyphBounds[glyphId] = bounds;
            metrics[glyphId] = glyph.SourceCffLeftSideBearing is { } sourceBearing
                ? glyph.Metrics with
                {
                    LeftSideBearing = CheckedInt16(
                        encoded.Bounds.MinX + glyph.Metrics.LeftSideBearing - sourceBearing)
                }
                : glyph.Metrics;
        }

        WriteU32(loca, _glyphs.Count * 4, checked((uint)glyf.Count));
        var maxp = new byte[32];
        WriteU32(maxp, 0, 0x00010000);
        WriteU16(maxp, 4, checked((ushort)_glyphs.Count));
        WriteU16(maxp, 6, checked((ushort)maxPoints));
        WriteU16(maxp, 8, checked((ushort)maxContours));
        WriteU16(maxp, 10, checked((ushort)maxCompositePoints));
        WriteU16(maxp, 12, checked((ushort)maxCompositeContours));
        WriteU16(maxp, 14, 1);
        WriteU16(maxp, 28, checked((ushort)maxComponentElements));
        WriteU16(maxp, 30, checked((ushort)maxComponentDepth));

        var tables = BuildCommonTables(trueType: true, UnionBounds(glyphBounds), metrics, glyphBounds).ToList();
        tables.Add(new FontTable("cmap", BuildCmap()));
        tables.Add(new FontTable("glyf", glyf.ToArray()));
        tables.Add(new FontTable("loca", loca));
        tables.Add(new FontTable("maxp", maxp));
        if (_hasLinearThresholds)
        {
            var ltsh = new byte[4 + _glyphs.Count];
            WriteU16(ltsh, 2, checked((ushort)_glyphs.Count));
            ltsh.AsSpan(4).Fill(1);
            tables.Add(new FontTable("LTSH", ltsh));
        }

        tables.AddRange(_passthroughTables);
        return SfntFont.Create(SfntContainerKind.TrueType, tables);
    }

    private static EncodedGlyph EncodeGlyph(GlyphOutline outline, GlyphWorkBudget? budget)
    {
        var (points, contourEnds, bounds) = ProcessTrueTypePoints(outline, true, budget);
        var endPoints = contourEnds.Select(value => checked((ushort)value)).ToList();
        var pointBounds = bounds ?? new PointBounds(0, 0, 0, 0);
        return new EncodedGlyph(
            EncodeSimpleGlyph(points, endPoints, pointBounds), pointBounds, points.Count, endPoints.Count);
    }

    /// <summary>
    /// TrueType 输出收集并限制点；CFF 定位只统计相同转换点的范围，不收集点序列。
    /// </summary>
    private static (List<TrueTypePoint> Points, List<int> ContourEnds, PointBounds? Bounds) ProcessTrueTypePoints(
        GlyphOutline outline, bool requireTrueTypeCoordinates, GlyphWorkBudget? budget)
    {
        var points = new List<TrueTypePoint>();
        var endPoints = new List<int>();
        PointBounds? bounds = null;

        void AddPoint(TrueTypePoint point)
        {
            if (requireTrueTypeCoordinates)
            {
                if (points.Count >= ushort.MaxValue)
                {
                    throw new InvalidOperationException("A generated TrueType glyph exceeds the point limit.");
                }

                points.Add(point);
            }

            bounds = bounds is { } current
                ? new PointBounds(
                    Math.Min(current.MinX, point.X), Math.Min(current.MinY, point.Y),
                    Math.Max(current.MaxX, point.X), Math.Max(current.MaxY, point.Y))
                : new PointBounds(point.X, point.Y, point.X, point.Y);
        }

        void AddCubic(CubicSegment cubic, FontPoint start, bool closesAtStart)
        {
            CubicCurveConverter.ConvertForTrueType(cubic, start, TrueTypeCurveError, (control, end, isLast) =>
            {
                budget?.Consume(1);
                AddPoint(ToTrueTypePoint(control, false, requireTrueTypeCoordinates));
                if (!(closesAtStart && isLast))
                {
                    AddPoint(ToTrueTypePoint(end, true, requireTrueTypeCoordinates));
                }
            });
        }

        foreach (var contour in outline.Contours)
        {
            if (requireTrueTypeCoordinates && endPoints.Count >= short.MaxValue)
            {
                throw new InvalidOperationException("A generated TrueType glyph exceeds the contour limit.");
            }

            if (contour.Segments.Count == 0)
            {
                // 退化轮廓（只有一个点、没有线段）在真实老字体里存在。它没有墨迹，
                // 但保留这个点才能让包围盒与源字体一致，因此写一个孤立 on-curve 点。
                var lonePoint = ToRoundedPoint(contour.Start, requireTrueTypeCoordinates);
                AddPoint(new TrueTypePoint(lonePoint.X, lonePoint.Y, true));
                if (requireTrueTypeCoordinates)
                {
                    endPoints.Add(points.Count - 1);
                }
                continue;
            }

            var start = ToRoundedPoint(contour.Start, requireTrueTypeCoordinates);
            AddPoint(new TrueTypePoint(start.X, start.Y, true));
            for (var segmentIndex = 0; segmentIndex < contour.Segments.Count; segmentIndex++)
            {
                var segment = contour.Segments[segmentIndex];
                var closesAtStart = segmentIndex == contour.Segments.Count - 1 && segment.End == contour.Start;
                switch (segment)
                {
                    case LineSegment line:
                        if (!closesAtStart)
                        {
                            AddPoint(ToTrueTypePoint(line.End, true, requireTrueTypeCoordinates));
                        }

                        break;
                    case QuadraticSegment quadratic:
                        AddPoint(ToTrueTypePoint(quadratic.Control, false, requireTrueTypeCoordinates));
                        // 连续两个 off-curve 点之间，渲染器会隐含一个取中点的 on-curve 点。
                        // 当本段终点正好等于「本段控点与下一段控点的中点」时省略该点：
                        // 几何完全等价，并且能复现原始字体的点数（否则未编辑往返会膨胀约 40%）。
                        if (!closesAtStart && !IsImpliedMidpoint(contour, segmentIndex))
                        {
                            AddPoint(ToTrueTypePoint(quadratic.End, true, requireTrueTypeCoordinates));
                        }

                        break;
                    case CubicSegment cubic:
                        AddCubic(cubic, segmentIndex == 0
                            ? contour.Start
                            : contour.Segments[segmentIndex - 1].End, closesAtStart);

                        break;
                    default:
                        throw new NotSupportedException($"Unsupported outline segment type: {segment.GetType().Name}.");
                }
            }

            if (requireTrueTypeCoordinates)
            {
                endPoints.Add(points.Count - 1);
            }
        }

        return (points, endPoints, bounds);
    }

    /// <summary>返回 TrueType 转换后的点范围（含转换产生的二次控点），供 CFF 对齐用。</summary>
    private static PointBounds? GetTrueTypePointBounds(GlyphOutline outline, GlyphWorkBudget? budget)
    {
        var (_, _, bounds) = ProcessTrueTypePoints(outline, false, budget);
        return bounds;
    }

    /// <summary>
    /// 判断某段二次曲线的终点是否只是「两侧控点的中点」，即 TrueType 的隐含点。
    /// 隐含点不需要显式存储，省略后渲染结果一致。
    /// </summary>
    private static bool IsImpliedMidpoint(GlyphContour contour, int segmentIndex)
    {
        if (contour.Segments[segmentIndex] is not QuadraticSegment current ||
            segmentIndex + 1 >= contour.Segments.Count ||
            contour.Segments[segmentIndex + 1] is not QuadraticSegment next)
        {
            return false;
        }

        return current.End.X == (current.Control.X + next.Control.X) / 2 &&
            current.End.Y == (current.Control.Y + next.Control.Y) / 2;
    }

    private static byte[] EncodeSimpleGlyph(List<TrueTypePoint> points, List<ushort> endPoints, PointBounds bounds)
    {
        var result = new List<byte>(10 + endPoints.Count * 2 + points.Count * 5);
        AddI16(result, checked((short)endPoints.Count));
        AddI16(result, checked((short)bounds.MinX));
        AddI16(result, checked((short)bounds.MinY));
        AddI16(result, checked((short)bounds.MaxX));
        AddI16(result, checked((short)bounds.MaxY));
        foreach (var endpoint in endPoints)
        {
            AddU16(result, endpoint);
        }

        AddU16(result, 0);
        var flags = new byte[points.Count];
        var xDeltas = new short[points.Count];
        var yDeltas = new short[points.Count];
        var previousX = 0;
        var previousY = 0;
        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            var deltaX = point.X - previousX;
            var deltaY = point.Y - previousY;
            if (deltaX is < short.MinValue or > short.MaxValue ||
                deltaY is < short.MinValue or > short.MaxValue)
            {
                throw new InvalidOperationException("A TrueType coordinate delta exceeds the signed 16-bit range.");
            }

            xDeltas[index] = (short)deltaX;
            yDeltas[index] = (short)deltaY;
            previousX = point.X;
            previousY = point.Y;
            flags[index] = (byte)(point.OnCurve ? 1 : 0);
            if (deltaX == 0)
            {
                flags[index] |= 0x10;
            }
            else if (Math.Abs(deltaX) <= byte.MaxValue)
            {
                flags[index] |= 0x02;
                if (deltaX > 0)
                {
                    flags[index] |= 0x10;
                }
            }

            if (deltaY == 0)
            {
                flags[index] |= 0x20;
            }
            else if (Math.Abs(deltaY) <= byte.MaxValue)
            {
                flags[index] |= 0x04;
                if (deltaY > 0)
                {
                    flags[index] |= 0x20;
                }
            }
        }

        result.AddRange(CompressFlags(flags));
        for (var index = 0; index < points.Count; index++)
        {
            if ((flags[index] & 0x02) != 0)
            {
                result.Add((byte)Math.Abs(xDeltas[index]));
            }
            else if ((flags[index] & 0x10) == 0)
            {
                AddI16(result, xDeltas[index]);
            }
        }

        for (var index = 0; index < points.Count; index++)
        {
            if ((flags[index] & 0x04) != 0)
            {
                result.Add((byte)Math.Abs(yDeltas[index]));
            }
            else if ((flags[index] & 0x20) == 0)
            {
                AddI16(result, yDeltas[index]);
            }
        }

        return result.ToArray();
    }

    /// <summary>按 glyf 的 REPEAT_FLAG 规则压缩标志字节，连续相同标志最多 256 个一组。</summary>
    private static byte[] CompressFlags(byte[] flags)
    {
        var compressed = new List<byte>(flags.Length);
        var index = 0;
        while (index < flags.Length)
        {
            var flag = flags[index];
            var repeat = 0;
            while (index + repeat + 1 < flags.Length && flags[index + repeat + 1] == flag && repeat < 255)
            {
                repeat++;
            }

            if (repeat == 0)
            {
                compressed.Add(flag);
            }
            else
            {
                compressed.Add((byte)(flag | 0x08));
                compressed.Add((byte)repeat);
            }

            index += repeat + 1;
        }

        return compressed.ToArray();
    }

    private static TrueTypePoint ToTrueTypePoint(FontPoint point, bool onCurve, bool requireTrueTypeCoordinates)
    {
        var rounded = ToRoundedPoint(point, requireTrueTypeCoordinates);
        return new TrueTypePoint(rounded.X, rounded.Y, onCurve);
    }

    private static (int X, int Y) ToRoundedPoint(FontPoint point, bool requireTrueTypeCoordinates)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
        {
            throw new InvalidOperationException("A generated TrueType outline contains a non-finite coordinate.");
        }

        var x = Math.Floor(point.X + 0.5);
        var y = Math.Floor(point.Y + 0.5);
        if (requireTrueTypeCoordinates &&
            (x is < short.MinValue or > short.MaxValue || y is < short.MinValue or > short.MaxValue))
        {
            throw new InvalidOperationException("A generated TrueType coordinate exceeds the signed 16-bit range.");
        }

        if (x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue)
        {
            throw new InvalidOperationException("A generated outline coordinate exceeds the supported range.");
        }

        return ((int)x, (int)y);
    }

    private static void AddU16(List<byte> data, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        data.AddRange(bytes.ToArray());
    }

    private static void AddI16(List<byte> data, short value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, value);
        data.AddRange(bytes.ToArray());
    }

    private static GlyphBounds? UnionBounds(IReadOnlyList<GlyphBounds?> glyphBounds)
    {
        GlyphBounds? result = null;
        foreach (var bounds in glyphBounds)
        {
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

    private readonly record struct TrueTypePoint(int X, int Y, bool OnCurve);
    private readonly record struct PointBounds(int MinX, int MinY, int MaxX, int MaxY);
    private sealed record EncodedGlyph(
        byte[] Data, PointBounds Bounds, int PointCount, int ContourCount);
}
