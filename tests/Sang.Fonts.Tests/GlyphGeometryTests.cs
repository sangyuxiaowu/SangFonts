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
}
