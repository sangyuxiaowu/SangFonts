namespace Sang.Fonts;

public sealed partial class TrueTypeGlyphReader
{
    private List<GlyphNode[]> ReadComposite(
        ReadOnlySpan<byte> data, HashSet<int> active, GlyphReadBudget budget, out int encodedLength)
    {
        const ushort words = 0x0001, xy = 0x0002, scale = 0x0008, more = 0x0020;
        const ushort xyScale = 0x0040, matrix = 0x0080, instructions = 0x0100;
        const ushort scaledOffset = 0x0800, unscaledOffset = 0x1000;
        var contours = new List<GlyphNode[]>();
        var points = new List<GlyphNode>();
        var position = 10;
        ushort flags;
        var hasInstructionFlag = false;

        do
        {
            Ensure(data, position, 4);
            flags = U16(data, position);
            // 组件标志是逐组件的，但指令块只有一份、位于最后一个组件之后；
            // 只要任一组件声明就有指令块，不能只看最后一个组件的标志。
            hasInstructionFlag |= (flags & instructions) != 0;
            var componentId = U16(data, position + 2);
            position += 4;
            var isWords = (flags & words) != 0;
            var isXy = (flags & xy) != 0;
            Ensure(data, position, isWords ? 4 : 2);
            int first;
            int second;
            if (isWords)
            {
                first = isXy ? I16(data, position) : U16(data, position);
                second = isXy ? I16(data, position + 2) : U16(data, position + 2);
                position += 4;
            }
            else
            {
                first = isXy ? unchecked((sbyte)data[position]) : data[position];
                second = isXy ? unchecked((sbyte)data[position + 1]) : data[position + 1];
                position += 2;
            }

            var transformFlags = flags & (scale | xyScale | matrix);
            if (transformFlags is not (0 or scale or xyScale or matrix) ||
                (flags & (scaledOffset | unscaledOffset)) == (scaledOffset | unscaledOffset))
            {
                throw new InvalidDataException("A TrueType component has conflicting transformation flags.");
            }

            double a = 1, b = 0, c = 0, d = 1;
            if (transformFlags == scale)
            {
                a = d = ReadF2Dot14(data, ref position);
            }
            else if (transformFlags == xyScale)
            {
                a = ReadF2Dot14(data, ref position);
                d = ReadF2Dot14(data, ref position);
            }
            else if (transformFlags == matrix)
            {
                a = ReadF2Dot14(data, ref position);
                b = ReadF2Dot14(data, ref position);
                c = ReadF2Dot14(data, ref position);
                d = ReadF2Dot14(data, ref position);
            }

            var component = ReadGlyphNodes(componentId, active, budget);
            budget.AddPoints(component.Sum(contour => contour.Length));
            var componentPoints = component.SelectMany(contour => contour).ToArray();
            if (componentPoints.Length > ushort.MaxValue - points.Count)
            {
                throw new InvalidDataException("A composite glyph exceeds the maximum number of points.");
            }

            for (var index = 0; index < componentPoints.Length; index++)
            {
                var node = componentPoints[index];
                componentPoints[index] = node with { Point = Transform(node.Point, a, b, c, d) };
            }

            FontPoint translation;
            if (isXy)
            {
                translation = new FontPoint(first, second);
                if ((flags & scaledOffset) != 0)
                {
                    translation = Transform(translation, a, b, c, d);
                }
            }
            else
            {
                if (first >= points.Count || second >= componentPoints.Length)
                {
                    throw new InvalidDataException("A TrueType component references an invalid attachment point.");
                }

                translation = new FontPoint(
                    points[first].Point.X - componentPoints[second].Point.X,
                    points[first].Point.Y - componentPoints[second].Point.Y);
            }

            var pointIndex = 0;
            foreach (var originalContour in component)
            {
                var result = new GlyphNode[originalContour.Length];
                for (var index = 0; index < result.Length; index++)
                {
                    var node = componentPoints[pointIndex++];
                    node = node with { Point = new FontPoint(node.Point.X + translation.X, node.Point.Y + translation.Y) };
                    result[index] = node;
                    points.Add(node);
                }

                contours.Add(result);
            }
        }
        while ((flags & more) != 0);

        if (hasInstructionFlag)
        {
            Ensure(data, position, 2);
            var length = U16(data, position);
            Ensure(data, position + 2, length);
            // 标志置位但长度为 0 表示没有实际指令，不能据此认定字体带提示。
            HasInstructions |= length != 0;
            position += 2 + length;
        }

        encodedLength = position;
        return contours;
    }

    private static double ReadF2Dot14(ReadOnlySpan<byte> data, ref int position)
    {
        Ensure(data, position, 2);
        var value = I16(data, position) / 16384.0;
        position += 2;
        return value;
    }

    private static FontPoint Transform(FontPoint point, double a, double b, double c, double d) =>
        new(point.X * a + point.Y * c, point.X * b + point.Y * d);
}
