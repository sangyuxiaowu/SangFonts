namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private static byte[] BuildType2CharString(GlyphOutline outline, int widthDelta, double offsetX)
    {
        var output = new List<byte>();
        WriteType2Number(output, widthDelta);
        var current = new FontPoint(0, 0);
        var sourceCurrent = current;
        foreach (var contour in outline.Contours)
        {
            if (contour.Segments.Count == 0)
            {
                throw new InvalidOperationException("A generated CFF contour must contain at least one segment.");
            }

            var start = new FontPoint(contour.Start.X + offsetX, contour.Start.Y);
            current = WriteType2Point(output, current, start);
            output.Add(21);
            sourceCurrent = start;
            foreach (var segment in contour.Segments)
            {
                switch (segment)
                {
                    case LineSegment line:
                        var lineEnd = new FontPoint(line.End.X + offsetX, line.End.Y);
                        current = WriteType2Point(output, current, lineEnd);
                        output.Add(5);
                        sourceCurrent = lineEnd;
                        break;
                    case QuadraticSegment quadratic:
                        var control = new FontPoint(quadratic.Control.X + offsetX, quadratic.Control.Y);
                        var quadraticEnd = new FontPoint(quadratic.End.X + offsetX, quadratic.End.Y);
                        var firstControl = new FontPoint(
                            sourceCurrent.X + 2 * (control.X - sourceCurrent.X) / 3,
                            sourceCurrent.Y + 2 * (control.Y - sourceCurrent.Y) / 3);
                        var secondControl = new FontPoint(
                            quadraticEnd.X + 2 * (control.X - quadraticEnd.X) / 3,
                            quadraticEnd.Y + 2 * (control.Y - quadraticEnd.Y) / 3);
                        current = WriteType2Curve(output, current, firstControl, secondControl, quadraticEnd);
                        sourceCurrent = quadraticEnd;
                        break;
                    case CubicSegment cubic:
                        var cubicEnd = new FontPoint(cubic.End.X + offsetX, cubic.End.Y);
                        current = WriteType2Curve(
                            output,
                            current,
                            new FontPoint(cubic.Control1.X + offsetX, cubic.Control1.Y),
                            new FontPoint(cubic.Control2.X + offsetX, cubic.Control2.Y),
                            cubicEnd);
                        sourceCurrent = cubicEnd;
                        break;
                    default:
                        throw new NotSupportedException(
                            $"Unsupported outline segment type: {segment.GetType().Name}.");
                }
            }
        }

        output.Add(14);
        return output.ToArray();
    }

    private static FontPoint WriteType2Curve(
        List<byte> output, FontPoint start, FontPoint control1, FontPoint control2, FontPoint end)
    {
        var current = WriteType2Point(output, start, control1);
        current = WriteType2Point(output, current, control2);
        current = WriteType2Point(output, current, end);
        output.Add(8);
        return current;
    }

    private static FontPoint WriteType2Point(List<byte> output, FontPoint current, FontPoint target)
    {
        var x = WriteType2Number(output, target.X - current.X);
        var y = WriteType2Number(output, target.Y - current.Y);
        return new FontPoint(current.X + x, current.Y + y);
    }

    private static double WriteType2Number(List<byte> output, double value)
    {
        if (!double.IsFinite(value))
        {
            throw new InvalidOperationException("A CFF Type 2 coordinate exceeds the supported 16.16 range.");
        }

        if (value is >= short.MinValue and <= short.MaxValue && value == Math.Truncate(value))
        {
            var integer = (int)value;
            if (integer is >= -107 and <= 107)
            {
                output.Add((byte)(integer + 139));
                return integer;
            }

            if (integer is >= 108 and <= 1131)
            {
                var adjusted = integer - 108;
                output.Add((byte)(247 + adjusted / 256));
                output.Add((byte)(adjusted % 256));
                return integer;
            }

            if (integer is >= -1131 and <= -108)
            {
                var adjusted = -integer - 108;
                output.Add((byte)(251 + adjusted / 256));
                output.Add((byte)(adjusted % 256));
                return integer;
            }

            if (integer is >= short.MinValue and <= short.MaxValue)
            {
                output.Add(28);
                AddI16(output, (short)integer);
                return integer;
            }
        }

        var fixedValue = Math.Round(value * 65536);
        if (fixedValue is < int.MinValue or > int.MaxValue)
        {
            throw new InvalidOperationException("A CFF Type 2 coordinate exceeds the supported 16.16 range.");
        }

        output.Add(255);
        AddI32(output, (int)fixedValue);
        return fixedValue / 65536;
    }
}
