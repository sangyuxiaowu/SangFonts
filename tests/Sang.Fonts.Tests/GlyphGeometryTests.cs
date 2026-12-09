namespace Sang.Fonts.Tests;

public sealed class GlyphGeometryTests
{
    [Fact]
    public void FindsActualQuadraticExtremumRatherThanControlPoint()
    {
        var outline = new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(50, 100), new FontPoint(100, 0))
            ])
        ]);

        Assert.Equal(new GlyphBounds(0, 0, 100, 50), GlyphGeometry.GetBounds(outline));
    }

    [Fact]
    public void FindsCubicExtremaAndIncludesMultipleContours()
    {
        var outline = new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new CubicSegment(new FontPoint(0, 100), new FontPoint(100, 100), new FontPoint(100, 0))
            ]),
            new GlyphContour(new FontPoint(-10, -20), [
                new LineSegment(new FontPoint(10, -20))
            ])
        ]);

        Assert.Equal(new GlyphBounds(-10, -20, 100, 75), GlyphGeometry.GetBounds(outline));
    }

    [Fact]
    public void FindsCubicExtremumAtVerySmallScale()
    {
        var contour = new GlyphContour(new FontPoint(0, 0), [
            new CubicSegment(new FontPoint(1, 0), new FontPoint(2, 1e-160), new FontPoint(3, 0))
        ]);
        Assert.InRange(GlyphGeometry.GetBounds(contour).YMax, 4.444444444e-161, 4.444444445e-161);
    }

    [Fact]
    public void EmptyOutlinesHaveNoBoundsAndNonFiniteControlsAreRejected()
    {
        Assert.Null(GlyphGeometry.GetBounds(new GlyphOutline([])));
        var invalid = new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(double.NaN, 0), new FontPoint(1, 1))
            ])
        ]);
        Assert.Throws<ArgumentException>(() => GlyphGeometry.GetBounds(invalid));
    }

    [Fact]
    public void TransformsAllCurvePointsWithoutChangingSource()
    {
        var outline = new GlyphOutline([
            new GlyphContour(new FontPoint(1, 2), [
                new QuadraticSegment(new FontPoint(3, 4), new FontPoint(5, 6)),
                new CubicSegment(new FontPoint(7, 8), new FontPoint(9, 10), new FontPoint(1, 2))
            ])
        ], declaredWidth: 612);
        var transform = new GlyphTransform(0, -1, 1, 0, 10, 20);

        var result = GlyphTransforms.Apply(outline, transform);

        Assert.Equal(new FontPoint(8, 21), result.Contours[0].Start);
        Assert.Equal(new QuadraticSegment(new FontPoint(6, 23), new FontPoint(4, 25)),
            result.Contours[0].Segments[0]);
        Assert.Equal(new CubicSegment(new FontPoint(2, 27), new FontPoint(0, 29), new FontPoint(8, 21)),
            result.Contours[0].Segments[1]);
        Assert.Equal(new FontPoint(1, 2), outline.Contours[0].Start);
        Assert.Equal(612, result.DeclaredWidth);
        Assert.Throws<ArgumentException>(() =>
            GlyphTransforms.Apply(outline, transform with { M11 = double.PositiveInfinity }));
    }

    [Fact]
    public void CurvedContourGeometryIncludesImplicitClosureAndPreservesShapeWhenReversed()
    {
        var contour = new GlyphContour(new FontPoint(0, 0), [
            new CubicSegment(new FontPoint(0, 4), new FontPoint(4, 4), new FontPoint(4, 0))
        ]);
        Assert.Equal(-9.6, GlyphGeometry.GetSignedArea(contour), 10);
        Assert.Equal(new GlyphBounds(0, 0, 4, 3), GlyphGeometry.GetBounds(contour));
        var closed = GlyphGeometry.CloseContour(contour);
        Assert.Equal(contour.Start, closed.Segments[^1].End);
        var reversed = GlyphGeometry.Reverse(contour);
        Assert.Equal(-GlyphGeometry.GetSignedArea(contour), GlyphGeometry.GetSignedArea(reversed), 10);
        Assert.Equal(new CubicSegment(new FontPoint(4, 4), new FontPoint(0, 4), contour.Start),
            reversed.Segments[1]);
        Assert.Equal(GlyphGeometry.Evaluate(contour.Start, contour.Segments[0], .25),
            GlyphGeometry.Evaluate(reversed.Segments[0].End, reversed.Segments[1], .75));
        var flipped = GlyphTransforms.Apply(contour, new GlyphTransform(1, 0, 0, -1, 2, 3));
        Assert.Equal(-GlyphGeometry.GetSignedArea(contour), GlyphGeometry.GetSignedArea(flipped), 10);
        Assert.Single(contour.Segments);
    }

    [Fact]
    public void FlatteningBoundsCurveDeviationAndRetainsDegenerateContours()
    {
        var curve = new CubicSegment(new FontPoint(0, 4), new FontPoint(4, 4), new FontPoint(4, 0));
        var contour = new GlyphContour(new FontPoint(0, 0), [curve]);
        const double tolerance = .005;
        var points = GlyphGeometry.Flatten(contour, tolerance);
        Assert.True(points.Count > 10);
        Assert.NotEqual(points[0], points[^1]);
        for (int i = 0; i <= 1000; i++)
        {
            var point = GlyphGeometry.Evaluate(contour.Start, curve, i / 1000.0);
            double distance = Enumerable.Range(0, points.Count)
                .Min(j => DistanceToSegment(point, points[j], points[(j + 1) % points.Count]));
            Assert.InRange(distance, 0, tolerance + 1e-10);
        }

        var single = new GlyphContour(new FontPoint(5, 6), []);
        Assert.Equal(new[] { single.Start }, GlyphGeometry.Flatten(single, tolerance));
        Assert.Equal(0, GlyphGeometry.GetSignedArea(single));
        Assert.Empty(GlyphGeometry.Reverse(single).Segments);
        Assert.Throws<ArgumentOutOfRangeException>(() => GlyphGeometry.Flatten(contour, 0));
        Assert.Throws<ArgumentException>(() => GlyphGeometry.CloseContour(
            new GlyphContour(new FontPoint(double.NaN, 0), [])));
    }

    [Fact]
    public void ConversionReportsEuclideanBoundAndPreservesOtherSegments()
    {
        var line = new LineSegment(new FontPoint(2, 0));
        var cubic = new CubicSegment(new FontPoint(2, 5), new FontPoint(8, 5), new FontPoint(8, 0));
        var quadratic = new QuadraticSegment(new FontPoint(4, -2), new FontPoint(0, 0));
        var contour = new GlyphContour(new FontPoint(0, 0), [line, cubic, quadratic]);
        var converted = CubicCurveConverter.ConvertContour(contour, .01);
        Assert.InRange(converted.MaximumErrorBound, 0, .01);
        Assert.Equal(line, converted.Contour.Segments[0]);
        Assert.Equal(quadratic, converted.Contour.Segments[^1]);
        Assert.DoesNotContain(converted.Contour.Segments, s => s is CubicSegment);
        var pieces = converted.Contour.Segments.Skip(1).SkipLast(1).Cast<QuadraticSegment>().ToArray();
        for (int i = 0; i < pieces.Length; i++)
        for (int j = 0; j <= 100; j++)
        {
            var original = GlyphGeometry.Evaluate(line.End, cubic, (i + j / 100.0) / pieces.Length);
            var pieceStart = i == 0 ? line.End : pieces[i - 1].End;
            var actual = GlyphGeometry.Evaluate(pieceStart, pieces[i], j / 100.0);
            Assert.InRange(Math.Sqrt(Math.Pow(original.X - actual.X, 2) + Math.Pow(original.Y - actual.Y, 2)),
                0, converted.MaximumErrorBound + 1e-10);
        }
        var elevated = GlyphGeometry.ElevateToCubic(cubic.End, quadratic);
        Assert.Equal(GlyphGeometry.Evaluate(cubic.End, quadratic, .5),
            GlyphGeometry.Evaluate(cubic.End, elevated, .5));
        Assert.Throws<ArgumentOutOfRangeException>(() => CubicCurveConverter.ConvertContour(contour, 0));
        Assert.Throws<ArgumentException>(() => CubicCurveConverter.ConvertContour(
            new GlyphContour(new FontPoint(0, 0), [new LineSegment(new FontPoint(double.NaN, 0))]), .1));
    }

    [Fact]
    public void TinyCurvesDoNotUnderflowFlatteningOrConversionError()
    {
        var contour = new GlyphContour(new FontPoint(0, 0), [
            new CubicSegment(new FontPoint(0, 1e-200), new FontPoint(1e-200, 1e-200),
                new FontPoint(1e-200, 0))
        ]);
        Assert.True(GlyphGeometry.Flatten(contour, 1e-202).Count > 2);
        var converted = CubicCurveConverter.ConvertContour(contour, 1e-202);
        Assert.True(converted.Contour.Segments.Count > 1);
        Assert.InRange(converted.MaximumErrorBound, double.Epsilon, 1e-202);
    }

    private static double DistanceToSegment(FontPoint point, FontPoint a, FontPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double length = dx * dx + dy * dy;
        double t = length == 0 ? 0 : Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / length, 0, 1);
        return Math.Sqrt(Math.Pow(point.X - a.X - t * dx, 2) + Math.Pow(point.Y - a.Y - t * dy, 2));
    }
}
