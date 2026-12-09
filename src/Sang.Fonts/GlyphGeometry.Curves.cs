namespace Sang.Fonts;

public static partial class GlyphGeometry
{
    private const int MaximumFlattenedPoints = 1_000_000;

    /// <summary>Gets exact curve bounds for one contour, including a single-point contour.</summary>
    public static GlyphBounds GetBounds(GlyphContour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        return GetBounds(new GlyphOutline([contour]))!.Value;
    }

    /// <summary>
    /// Gets the signed area of a contour, including its implicit closing line.
    /// Positive area is counterclockwise in a Y-up coordinate system.
    /// Self-intersections contribute algebraically; this does not classify holes.
    /// </summary>
    public static double GetSignedArea(GlyphContour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        GlyphCurveGeometry.Validate(contour.Start);
        double area = 0;
        var start = contour.Start;
        foreach (var segment in contour.Segments)
        {
            var curve = GlyphCurveGeometry.From(start, segment);
            area += curve.SignedArea(contour.Start);
            start = segment.End;
        }

        // The implicit closing line ends at the origin used by SignedArea and contributes zero.
        if (!double.IsFinite(area))
            throw new ArgumentException("The contour area exceeds the finite numerical range.", nameof(contour));
        return area;
    }

    /// <summary>
    /// Flattens a contour using a Euclidean control-hull distance bound in its coordinate units.
    /// Closure is implicit and the start point is not repeated; a single-point contour returns one point.
    /// </summary>
    public static IReadOnlyList<FontPoint> Flatten(GlyphContour contour, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(contour);
        if (!double.IsFinite(tolerance) || tolerance <= 0)
            throw new ArgumentOutOfRangeException(nameof(tolerance));
        GlyphCurveGeometry.Validate(contour.Start);
        var points = new List<FontPoint> { contour.Start };
        var pending = new Stack<(GlyphCurveGeometry Curve, int Depth)>();
        void Add(FontPoint point)
        {
            if (points.Count >= MaximumFlattenedPoints)
                throw new InvalidOperationException("Flattening exceeds the point budget.");
            points.Add(point);
        }

        var start = contour.Start;
        foreach (var segment in contour.Segments)
        {
            var curve = GlyphCurveGeometry.From(start, segment);
            if (segment is LineSegment)
            {
                Add(segment.End);
            }
            else
            {
                pending.Push((curve, 0));
                while (pending.TryPop(out var item))
                {
                    var c = item.Curve;
                    double flatness = Math.Max(GlyphCurveGeometry.DistanceToSegment(c.P1, c.P0, c.P3),
                        GlyphCurveGeometry.DistanceToSegment(c.P2, c.P0, c.P3));
                    if (!double.IsFinite(flatness))
                        throw new InvalidOperationException("Flattening exceeds the finite numerical range.");
                    if (flatness <= tolerance)
                        Add(c.P3);
                    else
                    {
                        if (item.Depth >= 32)
                            throw new InvalidOperationException("Flattening exceeds numerical resolution.");
                        var (left, right) = c.Split();
                        pending.Push((right, item.Depth + 1));
                        pending.Push((left, item.Depth + 1));
                    }
                }
            }
            start = segment.End;
        }

        if (points.Count > 1 && points[^1] == points[0])
            points.RemoveAt(points.Count - 1);
        return points.AsReadOnly();
    }

    /// <summary>Evaluates a line, quadratic or cubic segment at a parameter between zero and one.</summary>
    public static FontPoint Evaluate(FontPoint start, OutlineSegment segment, double t)
    {
        if (!double.IsFinite(t) || t < 0 || t > 1)
            throw new ArgumentOutOfRangeException(nameof(t));
        var point = GlyphCurveGeometry.From(start, segment).At(t);
        GlyphCurveGeometry.Validate(point);
        return point;
    }

    /// <summary>Exactly elevates a line or quadratic segment to cubic degree.</summary>
    public static CubicSegment ElevateToCubic(FontPoint start, OutlineSegment segment)
    {
        var curve = GlyphCurveGeometry.From(start, segment);
        GlyphCurveGeometry.Validate(curve.P1);
        GlyphCurveGeometry.Validate(curve.P2);
        return new CubicSegment(curve.P1, curve.P2, curve.P3);
    }

    /// <summary>
    /// Adds the implicit closing line when necessary. A single-point contour remains unchanged.
    /// This validates coordinates, not topology or nondegeneracy.
    /// </summary>
    public static GlyphContour CloseContour(GlyphContour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        GlyphCurveGeometry.Validate(contour.Start);
        var start = contour.Start;
        foreach (var segment in contour.Segments)
        {
            GlyphCurveGeometry.From(start, segment);
            start = segment.End;
        }
        return contour.Segments.Count == 0 || start == contour.Start
            ? contour
            : new GlyphContour(contour.Start, contour.Segments.Append(new LineSegment(contour.Start)));
    }

    /// <summary>Reverses winding without changing shape; an implicit closing line becomes explicit.</summary>
    public static GlyphContour Reverse(GlyphContour contour)
    {
        var closed = CloseContour(contour);
        var reversed = new OutlineSegment[closed.Segments.Count];
        for (int i = 0; i < closed.Segments.Count; i++)
        {
            var segment = closed.Segments[i];
            var end = i == 0 ? closed.Start : closed.Segments[i - 1].End;
            reversed[closed.Segments.Count - 1 - i] = segment switch
            {
                LineSegment => new LineSegment(end),
                QuadraticSegment quadratic => new QuadraticSegment(quadratic.Control, end),
                CubicSegment cubic => new CubicSegment(cubic.Control2, cubic.Control1, end),
                _ => throw new NotSupportedException($"Unsupported outline segment type: {segment.GetType().Name}.")
            };
        }
        return new GlyphContour(closed.Start, reversed);
    }
}

internal readonly record struct GlyphCurveGeometry(FontPoint P0, FontPoint P1, FontPoint P2, FontPoint P3)
{
    internal static void Validate(FontPoint point)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            throw new ArgumentException("Outline coordinates must be finite.");
    }

    internal static GlyphCurveGeometry From(FontPoint start, OutlineSegment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        Validate(start);
        Validate(segment.End);
        GlyphCurveGeometry curve = segment switch
        {
            LineSegment => new(start, Lerp(start, segment.End, 1.0 / 3),
                Lerp(start, segment.End, 2.0 / 3), segment.End),
            QuadraticSegment quadratic => new(start, Lerp(start, quadratic.Control, 2.0 / 3),
                Lerp(quadratic.End, quadratic.Control, 2.0 / 3), quadratic.End),
            CubicSegment cubic => new(start, cubic.Control1, cubic.Control2, cubic.End),
            _ => throw new NotSupportedException($"Unsupported outline segment type: {segment.GetType().Name}.")
        };
        Validate(curve.P1);
        Validate(curve.P2);
        return curve;
    }

    internal FontPoint At(double t)
    {
        var a = Lerp(P0, P1, t);
        var b = Lerp(P1, P2, t);
        var c = Lerp(P2, P3, t);
        return Lerp(Lerp(a, b, t), Lerp(b, c, t), t);
    }

    internal (GlyphCurveGeometry Left, GlyphCurveGeometry Right) Split()
    {
        var a = Lerp(P0, P1, .5);
        var b = Lerp(P1, P2, .5);
        var c = Lerp(P2, P3, .5);
        var d = Lerp(a, b, .5);
        var e = Lerp(b, c, .5);
        var f = Lerp(d, e, .5);
        return (new(P0, a, d, f), new(f, e, c, P3));
    }

    internal double SignedArea(FontPoint origin)
    {
        Span<double> x = stackalloc double[4];
        Span<double> y = stackalloc double[4];
        Coefficients(P0.X - origin.X, P1.X - origin.X, P2.X - origin.X, P3.X - origin.X, x);
        Coefficients(P0.Y - origin.Y, P1.Y - origin.Y, P2.Y - origin.Y, P3.Y - origin.Y, y);
        double area = 0;
        for (int i = 0; i < 4; i++)
        for (int j = 1; j < 4; j++)
            area += (x[i] * j * y[j] - y[i] * j * x[j]) / (i + j);
        return area / 2;
    }

    private static void Coefficients(double a, double b, double c, double d, Span<double> result)
    {
        result[0] = a;
        result[1] = 3 * (b - a);
        result[2] = 3 * (a - 2 * b + c);
        result[3] = d - a + 3 * (b - c);
    }

    private static FontPoint Lerp(FontPoint a, FontPoint b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    internal static double DistanceToSegment(FontPoint point, FontPoint a, FontPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double scale = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (!double.IsFinite(scale))
            return double.NaN;
        if (scale == 0)
            return double.Hypot(point.X - a.X, point.Y - a.Y);
        double sx = dx / scale, sy = dy / scale;
        double wx = (point.X - a.X) / scale, wy = (point.Y - a.Y) / scale;
        double projection = (wx * sx + wy * sy) / (sx * sx + sy * sy);
        if (!double.IsFinite(projection))
            return double.NaN;
        double t = Math.Clamp(projection, 0, 1);
        double x = point.X - (a.X + t * dx), y = point.Y - (a.Y + t * dy);
        return double.Hypot(x, y);
    }
}
