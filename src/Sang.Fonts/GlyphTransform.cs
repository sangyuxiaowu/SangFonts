namespace Sang.Fonts;

/// <summary>An affine transformation of glyph coordinates.</summary>
/// <param name="M11">The X contribution to transformed X.</param>
/// <param name="M12">The Y contribution to transformed X.</param>
/// <param name="M21">The X contribution to transformed Y.</param>
/// <param name="M22">The Y contribution to transformed Y.</param>
/// <param name="TranslateX">The horizontal translation.</param>
/// <param name="TranslateY">The vertical translation.</param>
public readonly record struct GlyphTransform(
    double M11, double M12, double M21, double M22, double TranslateX, double TranslateY);

/// <summary>Transforms glyph outlines without mutating their source contours.</summary>
public static class GlyphTransforms
{
    /// <summary>Applies an affine transformation to one contour without changing its source.</summary>
    public static GlyphContour Apply(GlyphContour contour, GlyphTransform transform)
    {
        ArgumentNullException.ThrowIfNull(contour);
        return Apply(new GlyphOutline([contour]), transform).Contours[0];
    }

    /// <summary>Applies an affine transformation to every point and control point.</summary>
    /// <param name="outline">The source glyph outline.</param>
    /// <param name="transform">The affine transformation.</param>
    /// <returns>A new glyph outline.</returns>
    /// <exception cref="ArgumentException">A coordinate or matrix coefficient is not finite.</exception>
    /// <exception cref="NotSupportedException">The outline contains an unknown segment type.</exception>
    public static GlyphOutline Apply(GlyphOutline outline, GlyphTransform transform)
    {
        ArgumentNullException.ThrowIfNull(outline);
        if (!double.IsFinite(transform.M11) || !double.IsFinite(transform.M12) ||
            !double.IsFinite(transform.M21) || !double.IsFinite(transform.M22) ||
            !double.IsFinite(transform.TranslateX) || !double.IsFinite(transform.TranslateY))
        {
            throw new ArgumentException("The glyph transformation must have finite coefficients.", nameof(transform));
        }

        var contours = new List<GlyphContour>(outline.Contours.Count);
        foreach (var contour in outline.Contours)
        {
            var segments = new List<OutlineSegment>(contour.Segments.Count);
            foreach (var segment in contour.Segments)
            {
                var end = ApplyPoint(segment.End, transform);
                segments.Add(segment switch
                {
                    LineSegment => new LineSegment(end),
                    QuadraticSegment quadratic => new QuadraticSegment(
                        ApplyPoint(quadratic.Control, transform), end),
                    CubicSegment cubic => new CubicSegment(
                        ApplyPoint(cubic.Control1, transform), ApplyPoint(cubic.Control2, transform), end),
                    _ => throw new NotSupportedException($"Unsupported outline segment type: {segment.GetType().Name}.")
                });
            }

            contours.Add(new GlyphContour(ApplyPoint(contour.Start, transform), segments));
        }

        return new GlyphOutline(contours, outline.DeclaredWidth);
    }

    private static FontPoint ApplyPoint(FontPoint point, GlyphTransform transform)
    {
        var x = transform.M11 * point.X + transform.M12 * point.Y + transform.TranslateX;
        var y = transform.M21 * point.X + transform.M22 * point.Y + transform.TranslateY;
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            throw new ArgumentException("The transformed outline contains non-finite coordinates.");
        }

        return new FontPoint(x, y);
    }
}
