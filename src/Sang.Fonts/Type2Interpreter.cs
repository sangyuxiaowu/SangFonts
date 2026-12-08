using System.Buffers.Binary;

namespace Sang.Fonts;

internal sealed partial class Type2Interpreter
{
    private const int MaximumOperations = 1_000_000;
    private readonly List<double> _stack = [];
    private readonly List<GlyphContour> _contours = [];
    private readonly CffCharStrings _charStrings;
    private readonly GlyphWorkBudget? _aggregateBudget;
    private List<OutlineSegment>? _segments;
    private FontPoint _point;
    private FontPoint _start;
    private bool _widthRead;
    private readonly double _defaultWidthX;
    private readonly double _nominalWidthX;
    private int _hintCount;
    private int _operations;

    internal bool HasHints { get; private set; }

    internal Type2Interpreter(CffCharStrings charStrings, GlyphWorkBudget? aggregateBudget)
    {
        _charStrings = charStrings;
        _aggregateBudget = aggregateBudget;
        _defaultWidthX = charStrings.DefaultWidthX;
        _nominalWidthX = charStrings.NominalWidthX;
    }

    internal GlyphOutline Read(ReadOnlySpan<byte> data)
    {
        Execute(data, depth: 0, isSubroutine: false);
        return new GlyphOutline(_contours, DeclaredWidth);
    }

    private bool Execute(ReadOnlySpan<byte> data, int depth, bool isSubroutine)
    {
        var position = 0;
        while (position < data.Length)
        {
            if (++_operations > MaximumOperations)
            {
                throw new NotSupportedException("The Type 2 glyph exceeds the character string work limit.");
            }

            _aggregateBudget?.Consume(1);
            var op = data[position++];
            if (op >= 32 || op is 28 or 255)
            {
                _stack.Add(ReadNumber(data, ref position, op));
                if (_stack.Count > 48)
                {
                    throw new InvalidDataException("A Type 2 operand stack exceeds 48 values.");
                }

                continue;
            }

            switch (op)
            {
                case 1 or 3 or 18 or 23:
                    ReadHints();
                    break;
                case 19 or 20:
                    ReadHints();
                    var maskLength = (_hintCount + 7) / 8;
                    Ensure(data, position, maskLength);
                    position += maskLength;
                    break;
                case 4:
                    Move(0, 1);
                    break;
                case 21:
                    Move(1, 1);
                    break;
                case 22:
                    Move(1, 0);
                    break;
                case 5:
                    RelativeLines();
                    break;
                case 6 or 7:
                    AlternatingLines(op == 6);
                    break;
                case 8:
                    RelativeCurves();
                    break;
                case 24:
                    CurveLine();
                    break;
                case 25:
                    LineCurve();
                    break;
                case 26 or 27:
                    AxisCurves(op == 27);
                    break;
                case 30 or 31:
                    AlternatingCurves(op == 31);
                    break;
                case 14:
                    if (isSubroutine)
                    {
                        throw new InvalidDataException("A Type 2 subroutine cannot contain endchar.");
                    }

                    ReadWidth(0);
                    if (_stack.Count != 0)
                    {
                        throw new NotSupportedException("Type 2 endchar composite accents are not supported.");
                    }

                    CloseContour();
                    if (position != data.Length)
                    {
                        throw new InvalidDataException("A Type 2 character string has trailing data.");
                    }

                    return true;
                case 10 or 29:
                    CallSubroutine(op, depth);
                    continue;
                case 11:
                    if (!isSubroutine || position != data.Length)
                    {
                        throw new InvalidDataException("A Type 2 return operator is outside a subroutine.");
                    }

                    return true;
                case 12:
                    Ensure(data, position, 1);
                    var escapedOperator = data[position++];
                    if (escapedOperator is >= 34 and <= 37)
                    {
                        Flex(escapedOperator);
                        break;
                    }

                    throw new NotSupportedException(
                        $"Type 2 escaped operator {escapedOperator} is not supported.");
                default:
                    throw new InvalidDataException($"The Type 2 operator {op} is invalid.");
            }

            _stack.Clear();
        }

        if (isSubroutine)
        {
            throw new InvalidDataException("A Type 2 subroutine has no return operator.");
        }

        throw new InvalidDataException("The Type 2 character string has no endchar operator.");
    }

    private double? DeclaredWidth { get; set; }

    private void CallSubroutine(byte op, int depth)
    {
        if (_stack.Count == 0)
        {
            throw new InvalidDataException("A Type 2 subroutine call has no index operand.");
        }

        var operand = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        if (operand != Math.Truncate(operand) || operand is < int.MinValue or > int.MaxValue)
        {
            throw new InvalidDataException("A Type 2 subroutine index is not an integer.");
        }

        var subroutineCount = op == 10
            ? _charStrings.LocalSubroutineCount
            : _charStrings.GlobalSubroutineCount;
        var bias = subroutineCount < 1240 ? 107 : subroutineCount < 33900 ? 1131 : 32768;
        var index = (int)operand + bias;
        if ((uint)index >= subroutineCount)
        {
            throw new InvalidDataException("A Type 2 subroutine index is outside its INDEX.");
        }

        if (depth >= 10)
        {
            throw new InvalidDataException("Type 2 subroutine nesting exceeds the limit of 10.");
        }

        var subroutine = op == 10
            ? _charStrings.GetLocalSubroutine(index).Span
            : _charStrings.GetGlobalSubroutine(index).Span;
        Execute(subroutine, depth + 1, isSubroutine: true);
    }

    private void Flex(byte op)
    {
        var required = op switch { 34 => 7, 35 => 13, 36 => 9, 37 => 11, _ => 0 };
        RequireCount(required);
        switch (op)
        {
            case 34:
                Curve(_stack[0], 0, _stack[1], _stack[2], _stack[3], 0);
                Curve(_stack[4], 0, _stack[5], -_stack[2], _stack[6], 0);
                break;
            case 35:
                Curve(_stack[0], _stack[1], _stack[2], _stack[3], _stack[4], _stack[5]);
                Curve(_stack[6], _stack[7], _stack[8], _stack[9], _stack[10], _stack[11]);
                break;
            case 36:
                Curve(_stack[0], _stack[1], _stack[2], _stack[3], _stack[4], 0);
                Curve(_stack[5], 0, _stack[6], _stack[7],
                    _stack[8], -(_stack[1] + _stack[3] + _stack[7]));
                break;
            case 37:
                var sumX = _stack[0] + _stack[2] + _stack[4] + _stack[6] + _stack[8];
                var sumY = _stack[1] + _stack[3] + _stack[5] + _stack[7] + _stack[9];
                var horizontalDominant = Math.Abs(sumX) > Math.Abs(sumY);
                var dx6 = horizontalDominant ? _stack[10] : -sumX;
                var dy6 = horizontalDominant ? -sumY : _stack[10];
                Curve(_stack[0], _stack[1], _stack[2], _stack[3], _stack[4], _stack[5]);
                Curve(_stack[6], _stack[7], _stack[8], _stack[9], dx6, dy6);
                break;
        }
    }

    private void ReadHints()
    {
        HasHints = true;
        if (!_widthRead)
        {
            if ((_stack.Count & 1) != 0)
            {
                DeclaredWidth = _nominalWidthX + _stack[0];
                _stack.RemoveAt(0);
            }
            else
            {
                DeclaredWidth = _defaultWidthX;
            }

            _widthRead = true;
        }

        if ((_stack.Count & 1) != 0)
        {
            throw new InvalidDataException("Type 2 hint operands must be pairs.");
        }

        _hintCount += _stack.Count / 2;
        if (_hintCount > 96)
        {
            throw new InvalidDataException("A Type 2 glyph exceeds the maximum hint count.");
        }
    }

    private void ReadWidth(int required)
    {
        if (!_widthRead)
        {
            if (_stack.Count == required + 1)
            {
                DeclaredWidth = _nominalWidthX + _stack[0];
                _stack.RemoveAt(0);
            }
            else
            {
                DeclaredWidth = _defaultWidthX;
            }

            _widthRead = true;
        }
    }

    private void Move(int hasX, int hasY)
    {
        var expected = hasX + hasY;
        ReadWidth(expected);
        RequireCount(expected);
        CloseContour();
        var x = hasX != 0 ? _stack[0] : 0;
        var y = hasY != 0 ? _stack[hasX] : 0;
        _point = Add(_point, x, y);
        _start = _point;
        _segments = [];
    }

    private void CloseContour()
    {
        if (_segments is null)
        {
            return;
        }

        if (_point != _start)
        {
            _segments.Add(new LineSegment(_start));
        }

        _contours.Add(new GlyphContour(_start, _segments));
        _segments = null;
    }

    private void Line(double x, double y)
    {
        if (_segments is null)
        {
            throw new InvalidDataException("A Type 2 line has no current contour.");
        }

        _point = Add(_point, x, y);
        _segments.Add(new LineSegment(_point));
    }

    private void Curve(double dx1, double dy1, double dx2, double dy2, double dx3, double dy3)
    {
        if (_segments is null)
        {
            throw new InvalidDataException("A Type 2 curve has no current contour.");
        }

        var control1 = Add(_point, dx1, dy1);
        var control2 = Add(control1, dx2, dy2);
        _point = Add(control2, dx3, dy3);
        _segments.Add(new CubicSegment(control1, control2, _point));
    }

    private static FontPoint Add(FontPoint point, double x, double y) => new(point.X + x, point.Y + y);

    private void RequireCount(int count)
    {
        if (_stack.Count != count)
        {
            throw new InvalidDataException("The Type 2 operator has an invalid number of operands.");
        }
    }

    private static double ReadNumber(ReadOnlySpan<byte> data, ref int position, byte first)
    {
        if (first is >= 32 and <= 246)
        {
            return first - 139;
        }

        if (first is >= 247 and <= 254)
        {
            Ensure(data, position, 1);
            var next = data[position++];
            return first <= 250
                ? (first - 247) * 256 + next + 108
                : -(first - 251) * 256 - next - 108;
        }

        var length = first == 28 ? 2 : 4;
        Ensure(data, position, length);
        var value = first == 28
            ? BinaryPrimitives.ReadInt16BigEndian(data[position..])
            : BinaryPrimitives.ReadInt32BigEndian(data[position..]) / 65536.0;
        position += length;
        return value;
    }

    private static void Ensure(ReadOnlySpan<byte> data, int offset, int length)
    {
        if (offset > data.Length || length > data.Length - offset)
        {
            throw new InvalidDataException("A Type 2 character string is truncated.");
        }
    }
}
