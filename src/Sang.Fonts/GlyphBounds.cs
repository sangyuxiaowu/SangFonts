namespace Sang.Fonts;

/// <summary>Exact outline bounds in the outline's coordinate units.</summary>
/// <param name="XMin">The minimum horizontal coordinate.</param>
/// <param name="YMin">The minimum vertical coordinate.</param>
/// <param name="XMax">The maximum horizontal coordinate.</param>
/// <param name="YMax">The maximum vertical coordinate.</param>
public readonly record struct GlyphBounds(double XMin, double YMin, double XMax, double YMax);

/// <summary>Computes the geometric bounds of glyph outlines.</summary>
public static partial class GlyphGeometry
{
    /// <summary>Gets exact curve bounds, or <see langword="null"/> for an empty outline.</summary>
    /// <param name="outline">The glyph outline.</param>
    /// <returns>The bounding rectangle, or <see langword="null"/> when there are no contours.</returns>
    /// <exception cref="ArgumentException">The outline contains non-finite coordinates.</exception>
    public static GlyphBounds? GetBounds(GlyphOutline outline)
    {
        ArgumentNullException.ThrowIfNull(outline);
        if (outline.Contours.Count == 0)
        {
            return null;
        }

        var bounds = new BoundsAccumulator();
        foreach (var contour in outline.Contours)
        {
            var start = contour.Start;
            bounds.Include(start);
            foreach (var segment in contour.Segments)
            {
                bounds.Include(segment.End);
                switch (segment)
                {
                    case LineSegment:
                        break;
                    case QuadraticSegment quadratic:
                        bounds.IncludeQuadratic(start, quadratic.Control, quadratic.End);
                        break;
                    case CubicSegment cubic:
                        bounds.IncludeCubic(start, cubic.Control1, cubic.Control2, cubic.End);
                        break;
                    default:
                        throw new NotSupportedException($"Unsupported outline segment type: {segment.GetType().Name}.");
                }

                start = segment.End;
            }
        }

        return bounds.Result;
    }

    private sealed class BoundsAccumulator
    {
        private double _xMin = double.PositiveInfinity;
        private double _yMin = double.PositiveInfinity;
        private double _xMax = double.NegativeInfinity;
        private double _yMax = double.NegativeInfinity;

        internal GlyphBounds Result => new(_xMin, _yMin, _xMax, _yMax);

        internal void Include(FontPoint point)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            {
                throw new ArgumentException("An outline point has non-finite coordinates.");
            }

            _xMin = Math.Min(_xMin, point.X);
            _yMin = Math.Min(_yMin, point.Y);
            _xMax = Math.Max(_xMax, point.X);
            _yMax = Math.Max(_yMax, point.Y);
        }

        internal void IncludeQuadratic(FontPoint start, FontPoint control, FontPoint end)
        {
            ValidateControl(control);
            IncludeQuadraticExtremum(start, control, end, start.X, control.X, end.X);
            IncludeQuadraticExtremum(start, control, end, start.Y, control.Y, end.Y);
        }

        internal void IncludeCubic(FontPoint start, FontPoint first, FontPoint second, FontPoint end)
        {
            ValidateControl(first);
            ValidateControl(second);
            IncludeCubicExtrema(start, first, second, end, start.X, first.X, second.X, end.X);
            IncludeCubicExtrema(start, first, second, end, start.Y, first.Y, second.Y, end.Y);
        }

        private static void ValidateControl(FontPoint control)
        {
            if (!double.IsFinite(control.X) || !double.IsFinite(control.Y))
            {
                throw new ArgumentException("An outline control point has non-finite coordinates.");
            }
        }

        private void IncludeQuadraticExtremum(
            FontPoint start, FontPoint control, FontPoint end, double a, double b, double c)
        {
            var denominator = a - 2 * b + c;
            if (denominator == 0)
            {
                return;
            }

            var t = (a - b) / denominator;
            if (t is > 0 and < 1)
            {
                var u = 1 - t;
                Include(new FontPoint(
                    u * u * start.X + 2 * u * t * control.X + t * t * end.X,
                    u * u * start.Y + 2 * u * t * control.Y + t * t * end.Y));
            }
        }

        private void IncludeCubicExtrema(
            FontPoint start, FontPoint first, FontPoint second, FontPoint end,
            double p0, double p1, double p2, double p3)
        {
            var a = -p0 + 3 * p1 - 3 * p2 + p3;
            var b = 2 * (p0 - 2 * p1 + p2);
            var c = p1 - p0;
            var scale = Math.Max(Math.Abs(a), Math.Max(Math.Abs(b), Math.Abs(c)));
            if (scale == 0)
            {
                return;
            }

            if (!double.IsFinite(scale))
            {
                throw new ArgumentException("The outline exceeds the finite numerical range.");
            }

            a /= scale;
            b /= scale;
            c /= scale;
            if (a == 0)
            {
                if (b != 0)
                {
                    IncludeCubicAt(start, first, second, end, -c / b);
                }

                return;
            }

            var discriminant = b * b - 4 * a * c;
            if (discriminant < 0)
            {
                return;
            }

            if (discriminant == 0)
            {
                IncludeCubicAt(start, first, second, end, -b / (2 * a));
                return;
            }

            var root = Math.Sqrt(discriminant);
            var q = -0.5 * (b + Math.CopySign(root, b));
            IncludeCubicAt(start, first, second, end, q / a);
            IncludeCubicAt(start, first, second, end, c / q);
        }

        private void IncludeCubicAt(FontPoint start, FontPoint first, FontPoint second, FontPoint end, double t)
        {
            if (t is <= 0 or >= 1)
            {
                return;
            }

            var u = 1 - t;
            Include(new FontPoint(
                u * u * u * start.X + 3 * u * u * t * first.X + 3 * u * t * t * second.X + t * t * t * end.X,
                u * u * u * start.Y + 3 * u * u * t * first.Y + 3 * u * t * t * second.Y + t * t * t * end.Y));
        }
    }
}
