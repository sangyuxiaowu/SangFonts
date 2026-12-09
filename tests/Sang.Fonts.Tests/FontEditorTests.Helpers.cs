using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts.Tests;

public sealed partial class FontEditorTests
{
    private static byte[] ConstantCmap(uint start, uint end, uint glyphId)
    {
        var table = new byte[40];
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(6), 10);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(8), 12);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(12), 13);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(16), 28);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(28), start);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(32), end);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(36), glyphId);
        return table;
    }

    private static int ReadPointCount(SfntFont font, int glyphId)
    {
        var glyf = font.GetTable("glyf").Span;
        var loca = font.GetTable("loca").Span;
        var head = font.GetTable("head").Span;
        var longOffsets = BinaryPrimitives.ReadInt16BigEndian(head[50..]) != 0;
        var offset = longOffsets
            ? (int)BinaryPrimitives.ReadUInt32BigEndian(loca[(glyphId * 4)..])
            : BinaryPrimitives.ReadUInt16BigEndian(loca[(glyphId * 2)..]) * 2;
        var next = longOffsets
            ? (int)BinaryPrimitives.ReadUInt32BigEndian(loca[(glyphId * 4 + 4)..])
            : BinaryPrimitives.ReadUInt16BigEndian(loca[(glyphId * 2 + 2)..]) * 2;
        if (next == offset)
        {
            return 0;
        }

        var contours = BinaryPrimitives.ReadInt16BigEndian(glyf[(int)offset..]);
        if (contours <= 0)
        {
            return 0;
        }

        var endPoints = glyf.Slice((int)offset + 10, contours * 2);
        var lastEndPoint = BinaryPrimitives.ReadUInt16BigEndian(endPoints[(contours * 2 - 2)..]);
        return lastEndPoint + 1;
    }

    private static FontEditor CreateFont()
    {
        var editor = FontEditor.Create(1000, "Generated Font", 800, -200);
        var glyphId = editor.AddGlyph(Box(), 600, 0);
        editor.MapCharacter('A', glyphId);
        return editor;
    }

    private static GlyphOutline Box() =>
        new([
            new GlyphContour(new FontPoint(0, 0),
            [
                new LineSegment(new FontPoint(500, 0)),
                new LineSegment(new FontPoint(500, 700)),
                new LineSegment(new FontPoint(0, 700)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]);

    private static string FixturePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);

    private readonly record struct GlyphHeader(short XMin, short YMin, short XMax, short YMax);

    private static GlyphHeader? ReadGlyphHeader(SfntFont font, int glyphId)
    {
        var glyf = font.GetTable("glyf").Span;
        var loca = font.GetTable("loca").Span;
        var offset = BinaryPrimitives.ReadUInt32BigEndian(loca[(glyphId * 4)..]);
        var next = BinaryPrimitives.ReadUInt32BigEndian(loca[(glyphId * 4 + 4)..]);
        if (next == offset)
        {
            return null;
        }

        var data = glyf[(int)offset..];
        if (BinaryPrimitives.ReadInt16BigEndian(data) == 0)
        {
            return null;
        }

        return new GlyphHeader(
            BinaryPrimitives.ReadInt16BigEndian(data[2..]),
            BinaryPrimitives.ReadInt16BigEndian(data[4..]),
            BinaryPrimitives.ReadInt16BigEndian(data[6..]),
            BinaryPrimitives.ReadInt16BigEndian(data[8..]));
    }

    private static FontPoint EvaluateCubic(FontPoint start, FontPoint c1, FontPoint c2, FontPoint end, double t)
    {
        var u = 1 - t;
        return new FontPoint(
            u * u * u * start.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * end.X,
            u * u * u * start.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * end.Y);
    }

    private static FontPoint EvaluateQuadratic(FontPoint start, FontPoint control, FontPoint end, double t)
    {
        var u = 1 - t;
        return new FontPoint(
            u * u * start.X + 2 * u * t * control.X + t * t * end.X,
            u * u * start.Y + 2 * u * t * control.Y + t * t * end.Y);
    }

    private static void AssertOutlineEqual(GlyphOutline expected, GlyphOutline actual)
    {
        Assert.Equal(expected.Contours.Count, actual.Contours.Count);
        for (var contourIndex = 0; contourIndex < expected.Contours.Count; contourIndex++)
        {
            Assert.Equal(expected.Contours[contourIndex].Start, actual.Contours[contourIndex].Start);
            Assert.Equal(expected.Contours[contourIndex].Segments, actual.Contours[contourIndex].Segments);
        }
    }

    private static void AssertOutlineTranslated(
        GlyphOutline expected, GlyphOutline actual, double deltaX, double tolerance = 0.02)
    {
        Assert.Equal(expected.Contours.Count, actual.Contours.Count);
        for (var contourIndex = 0; contourIndex < expected.Contours.Count; contourIndex++)
        {
            var expectedContour = expected.Contours[contourIndex];
            var actualContour = actual.Contours[contourIndex];
            Assert.Equal(expectedContour.Start.X + deltaX, actualContour.Start.X, tolerance);
            Assert.Equal(expectedContour.Start.Y, actualContour.Start.Y, tolerance);
            Assert.Equal(expectedContour.Segments.Count, actualContour.Segments.Count);
            for (var segmentIndex = 0; segmentIndex < expectedContour.Segments.Count; segmentIndex++)
            {
                var expectedSegment = expectedContour.Segments[segmentIndex];
                var actualSegment = actualContour.Segments[segmentIndex];
                switch (expectedSegment)
                {
                    case LineSegment line:
                        var actualLine = Assert.IsType<LineSegment>(actualSegment);
                        Assert.Equal(line.End.X + deltaX, actualLine.End.X, tolerance);
                        Assert.Equal(line.End.Y, actualLine.End.Y, tolerance);
                        break;
                    case QuadraticSegment quadratic:
                        var actualQuadratic = Assert.IsType<QuadraticSegment>(actualSegment);
                        Assert.Equal(quadratic.Control.X + deltaX, actualQuadratic.Control.X, tolerance);
                        Assert.Equal(quadratic.Control.Y, actualQuadratic.Control.Y, tolerance);
                        Assert.Equal(quadratic.End.X + deltaX, actualQuadratic.End.X, tolerance);
                        Assert.Equal(quadratic.End.Y, actualQuadratic.End.Y, tolerance);
                        break;
                    case CubicSegment cubic:
                        var actualCubic = Assert.IsType<CubicSegment>(actualSegment);
                        Assert.Equal(cubic.Control1.X + deltaX, actualCubic.Control1.X, tolerance);
                        Assert.Equal(cubic.Control1.Y, actualCubic.Control1.Y, tolerance);
                        Assert.Equal(cubic.Control2.X + deltaX, actualCubic.Control2.X, tolerance);
                        Assert.Equal(cubic.Control2.Y, actualCubic.Control2.Y, tolerance);
                        Assert.Equal(cubic.End.X + deltaX, actualCubic.End.X, tolerance);
                        Assert.Equal(cubic.End.Y, actualCubic.End.Y, tolerance);
                        break;
                    default:
                        throw new NotSupportedException(
                            $"Unsupported outline segment type: {expectedSegment.GetType().Name}.");
                }
            }
        }
    }
}
