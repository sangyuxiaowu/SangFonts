namespace Sang.Fonts;

/// <summary>Approximates cubic Bézier curves with quadratic Bézier segments.</summary>
public static class CubicCurveConverter
{
    private const int MaximumSubdivisionDepth = 24;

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
        Approximate(start, curve.Control1, curve.Control2, curve.End, maximumError, false, 0, true,
            (control, end, _) => result.Add(new QuadraticSegment(control, end)));
        return result.AsReadOnly();
    }

    internal static void ConvertForTrueType(
        CubicSegment curve, FontPoint start, double maximumError, Action<FontPoint, FontPoint, bool> emit)
    {
        ValidateInput(curve, start, maximumError);
        Approximate(start, curve.Control1, curve.Control2, curve.End, maximumError, true, 0, true, emit);
    }

    private static void Approximate(
        FontPoint start,
        FontPoint control1,
        FontPoint control2,
        FontPoint end,
        double maximumError,
        bool integerCoordinates,
        int depth,
        bool isLast,
        Action<FontPoint, FontPoint, bool> emit)
    {
        var control = new FontPoint(
            (3 * control1.X - start.X + 3 * control2.X - end.X) / 4,
            (3 * control1.Y - start.Y + 3 * control2.Y - end.Y) / 4);
        var quadraticStart = integerCoordinates ? Round(start) : start;
        var quadraticControl = integerCoordinates ? Round(control) : control;
        var quadraticEnd = integerCoordinates ? Round(end) : end;
        if (GetErrorBound(
                start, control1, control2, end,
                quadraticStart, quadraticControl, quadraticEnd) <= maximumError)
        {
            emit(quadraticControl, quadraticEnd, isLast);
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
        Approximate(start, p01, p012, midpoint, maximumError, integerCoordinates, depth + 1, false, emit);
        Approximate(midpoint, p123, p23, end, maximumError, integerCoordinates, depth + 1, isLast, emit);
    }

    private static double GetErrorBound(
        FontPoint cubicStart,
        FontPoint cubicControl1,
        FontPoint cubicControl2,
        FontPoint cubicEnd,
        FontPoint quadraticStart,
        FontPoint quadraticControl,
        FontPoint quadraticEnd)
    {
        var elevatedControl1 = new FontPoint(
            (quadraticStart.X + 2 * quadraticControl.X) / 3,
            (quadraticStart.Y + 2 * quadraticControl.Y) / 3);
        var elevatedControl2 = new FontPoint(
            (2 * quadraticControl.X + quadraticEnd.X) / 3,
            (2 * quadraticControl.Y + quadraticEnd.Y) / 3);
        return Math.Max(
            Math.Max(CoordinateError(cubicStart, quadraticStart), CoordinateError(cubicControl1, elevatedControl1)),
            Math.Max(CoordinateError(cubicControl2, elevatedControl2), CoordinateError(cubicEnd, quadraticEnd)));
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
