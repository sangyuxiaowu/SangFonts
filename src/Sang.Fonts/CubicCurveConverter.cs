namespace Sang.Fonts;

/// <summary>A converted contour and its maximum Euclidean control-hull error bound.</summary>
public sealed record QuadraticContourConversion(GlyphContour Contour, double MaximumErrorBound);

/// <summary>Approximates cubic Bézier curves with quadratic Bézier segments.</summary>
public static class CubicCurveConverter
{
    private const int MaximumSubdivisionDepth = 24;
    private const int MaximumContourSegments = 1_000_000;

    /// <summary>Converts one cubic curve while bounding the geometric error.</summary>
    /// <param name="curve">The cubic curve to approximate.</param>
    /// <param name="start">The curve's start point.</param>
    /// <param name="maximumError">The maximum permitted deviation of either coordinate in font units.</param>
    /// <returns>Quadratic segments in drawing order.</returns>
    public static IReadOnlyList<QuadraticSegment> Convert(
        CubicSegment curve, FontPoint start, double maximumError = 0.6)
    {
        ValidateInput(curve, start, maximumError);
        var result = new List<QuadraticSegment>();
        Approximate(start, curve.Control1, curve.Control2, curve.End, maximumError, false, false, 0, true,
            (control, end, _, _) => result.Add(new QuadraticSegment(control, end)));
        return result.AsReadOnly();
    }

    /// <summary>
    /// Converts the cubic segments in a contour, preserving lines, quadratics and closure.
    /// The error is a Euclidean control-hull bound in the contour's coordinate units.
    /// This does not certify or repair topology.
    /// </summary>
    public static QuadraticContourConversion ConvertContour(GlyphContour contour, double maximumError)
    {
        ArgumentNullException.ThrowIfNull(contour);
        if (!double.IsFinite(maximumError) || maximumError <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumError));

        GlyphCurveGeometry.Validate(contour.Start);
        var result = new List<OutlineSegment>();
        double maximum = 0;
        var start = contour.Start;
        void Add(OutlineSegment segment)
        {
            if (result.Count >= MaximumContourSegments)
                throw new InvalidOperationException("Quadratic conversion exceeds the segment budget.");
            result.Add(segment);
        }

        foreach (var segment in contour.Segments)
        {
            GlyphCurveGeometry.From(start, segment);
            if (segment is CubicSegment cubic)
            {
                Approximate(start, cubic.Control1, cubic.Control2, cubic.End, maximumError, false, true, 0, true,
                    (control, end, _, bound) =>
                    {
                        maximum = Math.Max(maximum, bound);
                        Add(new QuadraticSegment(control, end));
                    });
            }
            else
            {
                Add(segment);
            }
            start = segment.End;
        }

        return new QuadraticContourConversion(new GlyphContour(contour.Start, result), maximum);
    }

    internal static void ConvertForTrueType(
        CubicSegment curve, FontPoint start, double maximumError, Action<FontPoint, FontPoint, bool> emit)
    {
        ValidateInput(curve, start, maximumError);
        Approximate(start, curve.Control1, curve.Control2, curve.End, maximumError, true, false, 0, true,
            (control, end, isLast, _) => emit(control, end, isLast));
    }

    private static void Approximate(
        FontPoint start,
        FontPoint control1,
        FontPoint control2,
        FontPoint end,
        double maximumError,
        bool integerCoordinates,
        bool euclideanError,
        int depth,
        bool isLast,
        Action<FontPoint, FontPoint, bool, double> emit)
    {
        var control = new FontPoint(
            (3 * control1.X - start.X + 3 * control2.X - end.X) / 4,
            (3 * control1.Y - start.Y + 3 * control2.Y - end.Y) / 4);
        var quadraticStart = integerCoordinates ? Round(start) : start;
        var quadraticControl = integerCoordinates ? Round(control) : control;
        var quadraticEnd = integerCoordinates ? Round(end) : end;
        var error = GetErrorBound(
                start, control1, control2, end,
                quadraticStart, quadraticControl, quadraticEnd, euclideanError);
        if (!double.IsFinite(error))
            throw new InvalidOperationException("Quadratic conversion exceeds the finite numerical range.");
        if (error <= maximumError)
        {
            emit(quadraticControl, quadraticEnd, isLast, error);
            return;
        }

        if (depth == MaximumSubdivisionDepth)
        {
            throw new InvalidOperationException(
                $"A cubic curve cannot be represented within {maximumError} font units.");
        }

        var p01 = Midpoint(start, control1);
        var p12 = Midpoint(control1, control2);
        var p23 = Midpoint(control2, end);
        var p012 = Midpoint(p01, p12);
        var p123 = Midpoint(p12, p23);
        var midpoint = Midpoint(p012, p123);
        Approximate(start, p01, p012, midpoint, maximumError, integerCoordinates, euclideanError, depth + 1, false, emit);
        Approximate(midpoint, p123, p23, end, maximumError, integerCoordinates, euclideanError, depth + 1, isLast, emit);
    }

    private static double GetErrorBound(
        FontPoint cubicStart,
        FontPoint cubicControl1,
        FontPoint cubicControl2,
        FontPoint cubicEnd,
        FontPoint quadraticStart,
        FontPoint quadraticControl,
        FontPoint quadraticEnd,
        bool euclideanError)
    {
        var elevatedControl1 = new FontPoint(
            (quadraticStart.X + 2 * quadraticControl.X) / 3,
            (quadraticStart.Y + 2 * quadraticControl.Y) / 3);
        var elevatedControl2 = new FontPoint(
            (2 * quadraticControl.X + quadraticEnd.X) / 3,
            (2 * quadraticControl.Y + quadraticEnd.Y) / 3);
        double Error(FontPoint a, FontPoint b) => euclideanError
            ? double.Hypot(a.X - b.X, a.Y - b.Y)
            : CoordinateError(a, b);
        return Math.Max(
            Math.Max(Error(cubicStart, quadraticStart), Error(cubicControl1, elevatedControl1)),
            Math.Max(Error(cubicControl2, elevatedControl2), Error(cubicEnd, quadraticEnd)));
    }

    private static double CoordinateError(FontPoint first, FontPoint second) =>
        Math.Max(Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y));

    private static FontPoint Midpoint(FontPoint first, FontPoint second) =>
        new((first.X + second.X) / 2, (first.Y + second.Y) / 2);

    private static FontPoint Round(FontPoint point) =>
        new(Math.Floor(point.X + 0.5), Math.Floor(point.Y + 0.5));

    private static void ValidateInput(CubicSegment curve, FontPoint start, double maximumError)
    {
        if (!double.IsFinite(maximumError) || maximumError <= 0 ||
            !IsFinite(start) || !IsFinite(curve.Control1) || !IsFinite(curve.Control2) || !IsFinite(curve.End))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumError),
                "The curve coordinates must be finite and the maximum error must be positive.");
        }
    }

    private static bool IsFinite(FontPoint point) =>
        double.IsFinite(point.X) && double.IsFinite(point.Y);
}
