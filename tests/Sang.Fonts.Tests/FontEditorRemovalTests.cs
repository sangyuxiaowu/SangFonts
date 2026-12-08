using System.Buffers.Binary;

namespace Sang.Fonts.Tests;

public sealed class FontEditorRemovalTests
{
    [Theory]
    [InlineData("latin/base.ttf", GlyphOutlineKind.TrueType)]
    [InlineData("latin/fixture-cff.otf", GlyphOutlineKind.Cff)]
    public void RemovingSourceGlyphSynchronizesIdsAndGeneratedTables(
        string fileName, GlyphOutlineKind sourceKind)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath(fileName)));
        var sourceInfo = FontInfo.Read(source);
        var mapping = sourceInfo.Characters.Mappings.First(pair => pair.Value > 1);
        var sourceOutline = sourceKind == GlyphOutlineKind.TrueType
            ? new TrueTypeGlyphReader(source).ReadGlyph(mapping.Value)
            : new CffGlyphReader(source).ReadGlyph(mapping.Value);
        var editor = FontEditor.From(source);
        editor.RemoveGlyph(1);
        var expectedGlyphId = mapping.Value - 1;

        Assert.Equal(expectedGlyphId, editor.CharacterMappings[mapping.Key]);
        var trueType = editor.BuildTrueType();
        var cff = editor.BuildOpenTypeCff();
        Assert.Equal(editor.GlyphCount, FontMetrics.Read(trueType).GlyphCount);
        Assert.Equal(editor.GlyphCount, CffCharStrings.Read(cff).GlyphCount);
        Assert.Equal(expectedGlyphId, CharacterMap.Read(trueType).Mappings[mapping.Key]);
        Assert.Equal(expectedGlyphId, CharacterMap.Read(cff).Mappings[mapping.Key]);

        if (sourceKind == GlyphOutlineKind.TrueType)
        {
            AssertOutlineStructure(sourceOutline, new TrueTypeGlyphReader(trueType).ReadGlyph(expectedGlyphId));
            AssertPostNamesShifted(source, trueType, editor.GlyphCount);
        }
        else
        {
            // CFF 输出按「lsb - 点包围盒下界」整体平移轮廓（charstring 坐标不会被按 lsb 摆放），
            // 比对时先按首点的位移求出这段平移量，再验整条轮廓是刚性平移。
            var actualOutline = new CffGlyphReader(cff).ReadGlyph(expectedGlyphId);
            var delta = actualOutline.Contours[0].Start.X - sourceOutline.Contours[0].Start.X;
            AssertOutlineTranslated(sourceOutline, actualOutline, delta);
            var lsb = FontMetrics.Read(cff).GetGlyphMetrics(expectedGlyphId).LeftSideBearing;
            Assert.Equal(
                sourceInfo.Glyphs[mapping.Value].Metrics.LeftSideBearing, lsb);
        }
    }

    private static void AssertPostNamesShifted(SfntFont source, SfntFont generated, int glyphCount)
    {
        var sourcePost = source.GetTable("post").Span;
        var generatedPost = generated.GetTable("post").Span;
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16BigEndian(generatedPost));
        Assert.Equal(glyphCount, BinaryPrimitives.ReadUInt16BigEndian(generatedPost[32..]));
        for (var glyphId = 1; glyphId < glyphCount; glyphId++)
        {
            var oldIndex = BinaryPrimitives.ReadUInt16BigEndian(sourcePost[(34 + (glyphId + 1) * 2)..]);
            var newIndex = BinaryPrimitives.ReadUInt16BigEndian(generatedPost[(34 + glyphId * 2)..]);
            Assert.Equal(oldIndex, newIndex);
        }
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

    private static void AssertOutlineStructure(GlyphOutline expected, GlyphOutline actual)
    {
        Assert.Equal(expected.Contours.Count, actual.Contours.Count);
        for (var contourIndex = 0; contourIndex < expected.Contours.Count; contourIndex++)
        {
            Assert.Equal(
                expected.Contours[contourIndex].Segments.Count,
                actual.Contours[contourIndex].Segments.Count);
        }
    }

    private static string FixturePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
}
