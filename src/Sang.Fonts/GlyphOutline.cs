using System.Collections.ObjectModel;

namespace Sang.Fonts;

/// <summary>A point in the coordinate system of its outline.</summary>
/// <param name="X">The horizontal coordinate.</param>
/// <param name="Y">The vertical coordinate.</param>
public readonly record struct FontPoint(double X, double Y);

/// <summary>A segment in a closed glyph contour.</summary>
/// <param name="End">The end point of the segment.</param>
public abstract record OutlineSegment(FontPoint End);

/// <summary>A straight-line contour segment.</summary>
/// <param name="End">The end point of the segment.</param>
public sealed record LineSegment(FontPoint End) : OutlineSegment(End);

/// <summary>A quadratic Bézier contour segment.</summary>
/// <param name="Control">The control point.</param>
/// <param name="End">The end point of the segment.</param>
public sealed record QuadraticSegment(FontPoint Control, FontPoint End) : OutlineSegment(End);

/// <summary>A cubic Bézier contour segment.</summary>
/// <param name="Control1">The first control point.</param>
/// <param name="Control2">The second control point.</param>
/// <param name="End">The end point of the segment.</param>
public sealed record CubicSegment(FontPoint Control1, FontPoint Control2, FontPoint End) : OutlineSegment(End);

/// <summary>A closed contour composed of line or curve segments.</summary>
public sealed class GlyphContour
{
    private readonly ReadOnlyCollection<OutlineSegment> _segments;

    /// <summary>Creates a contour from a start point and ordered segments.</summary>
    /// <param name="start">The starting point.</param>
    /// <param name="segments">The segments in drawing order.</param>
    public GlyphContour(FontPoint start, IEnumerable<OutlineSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        Start = start;
        var copy = segments.ToArray();
        if (copy.Any(segment => segment is null))
        {
            throw new ArgumentException("A contour cannot contain null segments.", nameof(segments));
        }

        _segments = Array.AsReadOnly(copy);
    }

    /// <summary>Gets the start of the closed contour.</summary>
    public FontPoint Start { get; }

    /// <summary>Gets the segments in drawing order.</summary>
    public IReadOnlyList<OutlineSegment> Segments => _segments;
}

/// <summary>The contours making up a glyph outline.</summary>
public sealed class GlyphOutline
{
    private readonly ReadOnlyCollection<GlyphContour> _contours;

    /// <summary>Creates a glyph outline from closed contours.</summary>
    /// <param name="contours">The glyph's contours.</param>
    /// <param name="declaredWidth">The width declared by a CFF Type 2 character string, if available.</param>
    public GlyphOutline(IEnumerable<GlyphContour> contours, double? declaredWidth = null)
    {
        ArgumentNullException.ThrowIfNull(contours);
        if (declaredWidth is { } width && !double.IsFinite(width))
        {
            throw new ArgumentOutOfRangeException(nameof(declaredWidth), "A declared width must be finite.");
        }

        var copy = contours.ToArray();
        if (copy.Any(contour => contour is null))
        {
            throw new ArgumentException("An outline cannot contain null contours.", nameof(contours));
        }

        _contours = Array.AsReadOnly(copy);
        DeclaredWidth = declaredWidth;
    }

    /// <summary>Gets the glyph's contours.</summary>
    public IReadOnlyList<GlyphContour> Contours => _contours;

    /// <summary>Gets the width declared by a CFF Type 2 character string, when available.</summary>
    public double? DeclaredWidth { get; }
}
