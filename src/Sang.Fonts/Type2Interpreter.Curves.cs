namespace Sang.Fonts;

internal sealed partial class Type2Interpreter
{
    private void RelativeLines()
    {
        if (_stack.Count < 2 || _stack.Count % 2 != 0)
        {
            throw new InvalidDataException("A Type 2 rlineto requires coordinate pairs.");
        }

        for (var index = 0; index < _stack.Count; index += 2)
        {
            Line(_stack[index], _stack[index + 1]);
        }
    }

    private void AlternatingLines(bool horizontal)
    {
        if (_stack.Count == 0)
        {
            throw new InvalidDataException("A Type 2 line operator requires operands.");
        }

        foreach (var value in _stack)
        {
            Line(horizontal ? value : 0, horizontal ? 0 : value);
            horizontal = !horizontal;
        }
    }

    private void RelativeCurves()
    {
        if (_stack.Count < 6 || _stack.Count % 6 != 0)
        {
            throw new InvalidDataException("A Type 2 rrcurveto requires groups of six operands.");
        }

        for (var index = 0; index < _stack.Count; index += 6)
        {
            CurveAt(index);
        }
    }

    private void CurveLine()
    {
        if (_stack.Count < 8 || (_stack.Count - 2) % 6 != 0)
        {
            throw new InvalidDataException("A Type 2 rcurveline has invalid operands.");
        }

        for (var index = 0; index < _stack.Count - 2; index += 6)
        {
            CurveAt(index);
        }

        Line(_stack[^2], _stack[^1]);
    }

    private void LineCurve()
    {
        if (_stack.Count < 8 || (_stack.Count - 6) % 2 != 0)
        {
            throw new InvalidDataException("A Type 2 rlinecurve has invalid operands.");
        }

        for (var index = 0; index < _stack.Count - 6; index += 2)
        {
            Line(_stack[index], _stack[index + 1]);
        }

        CurveAt(_stack.Count - 6);
    }

    private void CurveAt(int index) =>
        Curve(_stack[index], _stack[index + 1], _stack[index + 2], _stack[index + 3],
            _stack[index + 4], _stack[index + 5]);

    private void AxisCurves(bool horizontal)
    {
        if (_stack.Count < 4 || _stack.Count % 4 is not (0 or 1))
        {
            throw new InvalidDataException("A Type 2 axis curve has invalid operands.");
        }

        var index = 0;
        var initial = _stack.Count % 4 == 1 ? _stack[index++] : 0;
        while (index < _stack.Count)
        {
            var a = _stack[index++];
            var b = _stack[index++];
            var c = _stack[index++];
            var d = _stack[index++];
            if (horizontal)
            {
                Curve(a, initial, b, c, d, 0);
            }
            else
            {
                Curve(initial, a, b, c, 0, d);
            }

            initial = 0;
        }
    }

    private void AlternatingCurves(bool horizontal)
    {
        if (_stack.Count < 4 || _stack.Count % 4 is not (0 or 1))
        {
            throw new InvalidDataException("A Type 2 alternating curve has invalid operands.");
        }

        var index = 0;
        while (index < _stack.Count)
        {
            var a = _stack[index++];
            var b = _stack[index++];
            var c = _stack[index++];
            var d = _stack[index++];
            var final = _stack.Count - index == 1 ? _stack[index++] : 0;
            if (horizontal)
            {
                Curve(a, 0, b, c, final, d);
            }
            else
            {
                Curve(0, a, b, c, d, final);
            }

            horizontal = !horizontal;
        }
    }
}
