using System.Buffers.Binary;

namespace Sang.Fonts;

internal static class Woff2GlyfEncoder
{
    private const int GlyphHeaderSize = 10;
    private const ushort MoreComponentsFlag = 0x0020;
    private const ushort ArgWordsFlag = 0x0001;
    private const ushort ScaleFlag = 0x0008;
    private const ushort XyScaleFlag = 0x0040;
    private const ushort MatrixFlag = 0x0080;
    private const ushort InstructionsFlag = 0x0100;

    internal static (byte[] Data, uint OriginalGlyfLength, uint OriginalLocaLength) Transform(SfntFont font)
    {
        var head = Required(font, "head", 54);
        var maxp = Required(font, "maxp", 6);
        var glyf = Required(font, "glyf", 0);
        var loca = Required(font, "loca", 0);
        var glyphCount = ReadUInt16(maxp, 4);
        var indexFormat = ReadInt16(head, 50);
        if (glyphCount == 0 || indexFormat is not (0 or 1))
        {
            throw new InvalidDataException("The TrueType glyph count or 'loca' format is invalid.");
        }

        var offsets = ReadOffsets(loca, glyf.Length, glyphCount, indexFormat);
        using var nContours = new MemoryStream();
        using var nPoints = new MemoryStream();
        using var flags = new MemoryStream();
        using var glyphStream = new MemoryStream();
        using var compositeStream = new MemoryStream();
        using var bboxStream = new MemoryStream();
        using var instructionStream = new MemoryStream();
        var bboxBitmap = new byte[((glyphCount + 31) / 32) * 4];
        var overlapBitmap = new byte[(glyphCount + 7) / 8];
        var hasOverlap = false;

        for (var glyphId = 0; glyphId < glyphCount; glyphId++)
        {
            var data = glyf.AsSpan(offsets[glyphId], offsets[glyphId + 1] - offsets[glyphId]);
            if (data.IsEmpty)
            {
                WriteInt16(nContours, 0);
                continue;
            }

            if (data.Length < GlyphHeaderSize)
            {
                throw new InvalidDataException("A TrueType glyph header is truncated.");
            }

            var contourCount = ReadInt16(data, 0);
            WriteInt16(nContours, contourCount);
            if (contourCount == 0)
            {
                if (ReadInt16(data, 2) != 0 || ReadInt16(data, 4) != 0 ||
                    ReadInt16(data, 6) != 0 || ReadInt16(data, 8) != 0)
                {
                    throw new InvalidDataException("An empty TrueType glyph has a nonzero bounding box.");
                }

                continue;
            }

            var bounds = (
                XMin: ReadInt16(data, 2),
                YMin: ReadInt16(data, 4),
                XMax: ReadInt16(data, 6),
                YMax: ReadInt16(data, 8));
            if (contourCount > 0)
            {
                EncodeSimpleGlyph(
                    glyphId, contourCount, data, bounds, bboxBitmap, bboxStream,
                    nPoints, flags, glyphStream, instructionStream,
                    overlapBitmap, ref hasOverlap);
            }
            else if (contourCount == -1)
            {
                SetBit(bboxBitmap, glyphId);
                WriteBounds(bboxStream, bounds);
                EncodeCompositeGlyph(data, compositeStream, glyphStream, instructionStream);
            }
            else
            {
                throw new InvalidDataException("A TrueType glyph has an invalid contour count.");
            }
        }

        using var transformed = new MemoryStream();
        WriteUInt16(transformed, 0);
        WriteUInt16(transformed, hasOverlap ? (ushort)1 : (ushort)0);
        WriteUInt16(transformed, glyphCount);
        WriteUInt16(transformed, (ushort)indexFormat);
        WriteUInt32(transformed, (uint)nContours.Length);
        WriteUInt32(transformed, (uint)nPoints.Length);
        WriteUInt32(transformed, (uint)flags.Length);
        WriteUInt32(transformed, (uint)glyphStream.Length);
        WriteUInt32(transformed, (uint)compositeStream.Length);
        WriteUInt32(transformed, (uint)(bboxBitmap.Length + bboxStream.Length));
        WriteUInt32(transformed, (uint)instructionStream.Length);
        transformed.Write(nContours.ToArray());
        transformed.Write(nPoints.ToArray());
        transformed.Write(flags.ToArray());
        transformed.Write(glyphStream.ToArray());
        transformed.Write(compositeStream.ToArray());
        transformed.Write(bboxBitmap);
        transformed.Write(bboxStream.ToArray());
        transformed.Write(instructionStream.ToArray());
        if (hasOverlap)
        {
            transformed.Write(overlapBitmap);
        }

        return (transformed.ToArray(), (uint)glyf.Length, (uint)loca.Length);
    }

    private static void EncodeSimpleGlyph(
        int glyphId,
        short contourCount,
        ReadOnlySpan<byte> data,
        (short XMin, short YMin, short XMax, short YMax) bounds,
        byte[] bboxBitmap,
        Stream bboxStream,
        Stream nPoints,
        Stream flagsStream,
        Stream glyphStream,
        Stream instructionStream,
        byte[] overlapBitmap,
        ref bool hasOverlap)
    {
        var position = GlyphHeaderSize;
        if (data.Length < position + contourCount * 2 + 2)
        {
            throw new InvalidDataException("A TrueType glyph contour endpoint array is truncated.");
        }

        var endpoints = new ushort[contourCount];
        var pointCount = 0;
        for (var contour = 0; contour < contourCount; contour++)
        {
            var endpoint = ReadUInt16(data, position);
            position += 2;
            if (contour > 0 && endpoint <= endpoints[contour - 1])
            {
                throw new InvalidDataException("TrueType contour endpoints are not strictly increasing.");
            }

            endpoints[contour] = endpoint;
        }

        pointCount = endpoints[^1] + 1;
        var instructionLength = ReadUInt16(data, position);
        position += 2;
        Ensure(data, position, instructionLength);
        var instructions = data.Slice(position, instructionLength);
        position += instructionLength;
        var pointFlags = ReadFlags(data, ref position, pointCount);
        var x = ReadCoordinates(data, ref position, pointFlags, 0x02, 0x10);
        var y = ReadCoordinates(data, ref position, pointFlags, 0x04, 0x20);
        if (data[position..].IndexOfAnyExcept((byte)0) >= 0)
        {
            throw new InvalidDataException("A TrueType simple glyph contains unexpected trailing data.");
        }

        var pointsInContour = 0;
        for (var contour = 0; contour < endpoints.Length; contour++)
        {
            var count = endpoints[contour] - pointsInContour + 1;
            Write255UInt16(nPoints, count);
            pointsInContour = endpoints[contour] + 1;
        }

        var calculatedBounds = (
            XMin: x.Min(), YMin: y.Min(), XMax: x.Max(), YMax: y.Max());
        if (calculatedBounds != bounds)
        {
            SetBit(bboxBitmap, glyphId);
            WriteBounds(bboxStream, bounds);
        }

        if ((pointFlags[0] & 0x40) != 0)
        {
            SetBit(overlapBitmap, glyphId);
            hasOverlap = true;
        }

        var previousX = 0;
        var previousY = 0;
        for (var point = 0; point < pointCount; point++)
        {
            var dx = x[point] - previousX;
            var dy = y[point] - previousY;
            previousX = x[point];
            previousY = y[point];
            EncodeTriplet(dx, dy, (pointFlags[point] & 1) != 0, flagsStream, glyphStream);
        }

        Write255UInt16(glyphStream, instructionLength);
        instructionStream.Write(instructions);
    }

    private static void EncodeCompositeGlyph(
        ReadOnlySpan<byte> data,
        Stream compositeStream,
        Stream glyphStream,
        Stream instructionStream)
    {
        var position = GlyphHeaderSize;
        var hasInstructions = false;
        ushort componentFlags;
        do
        {
            Ensure(data, position, 4);
            componentFlags = ReadUInt16(data, position);
            hasInstructions |= (componentFlags & InstructionsFlag) != 0;
            var argumentLength = (componentFlags & ArgWordsFlag) != 0 ? 4 : 2;
            var transformLength = (componentFlags & MatrixFlag) != 0
                ? 8
                : (componentFlags & XyScaleFlag) != 0
                    ? 4
                    : (componentFlags & ScaleFlag) != 0 ? 2 : 0;
            var componentLength = 4 + argumentLength + transformLength;
            Ensure(data, position, componentLength);
            compositeStream.Write(data.Slice(position, componentLength));
            position += componentLength;
        }
        while ((componentFlags & MoreComponentsFlag) != 0);

        if (hasInstructions)
        {
            Ensure(data, position, 2);
            var instructionLength = ReadUInt16(data, position);
            position += 2;
            Ensure(data, position, instructionLength);
            Write255UInt16(glyphStream, instructionLength);
            instructionStream.Write(data.Slice(position, instructionLength));
            position += instructionLength;
        }

        if (position != data.Length && data[position..].IndexOfAnyExcept((byte)0) >= 0)
        {
            throw new InvalidDataException("A TrueType composite glyph contains unexpected trailing data.");
        }
    }

    private static byte[] ReadFlags(ReadOnlySpan<byte> data, ref int position, int count)
    {
        var flags = new byte[count];
        for (var index = 0; index < count; index++)
        {
            Ensure(data, position, 1);
            var flag = data[position++];
            if ((flag & 0x80) != 0)
            {
                throw new NotSupportedException("Cubic TrueType point flags are not supported by WOFF2.");
            }

            flags[index] = flag;
            if ((flag & 0x08) != 0)
            {
                Ensure(data, position, 1);
                var repeat = data[position++];
                if (repeat > count - index - 1)
                {
                    throw new InvalidDataException("A TrueType point flag repeat exceeds the point count.");
                }

                for (var repeated = 0; repeated < repeat; repeated++)
                {
                    flags[++index] = flag;
                }
            }
        }

        return flags;
    }

    private static int[] ReadCoordinates(
        ReadOnlySpan<byte> data,
        ref int position,
        byte[] flags,
        byte shortBit,
        byte sameBit)
    {
        var coordinates = new int[flags.Length];
        var current = 0;
        for (var index = 0; index < flags.Length; index++)
        {
            if ((flags[index] & shortBit) != 0)
            {
                Ensure(data, position, 1);
                var magnitude = data[position++];
                current = checked(current + ((flags[index] & sameBit) != 0 ? magnitude : -magnitude));
            }
            else if ((flags[index] & sameBit) == 0)
            {
                Ensure(data, position, 2);
                current = checked(current + ReadInt16(data, position));
                position += 2;
            }

            if (current is < short.MinValue or > short.MaxValue)
            {
                throw new InvalidDataException("A TrueType coordinate exceeds Int16.");
            }

            coordinates[index] = current;
        }

        return coordinates;
    }

    private static void EncodeTriplet(int dx, int dy, bool onCurve, Stream flags, Stream glyphStream)
    {
        var absX = Math.Abs(dx);
        var absY = Math.Abs(dy);
        var signBits = (dx >= 0 ? 1 : 0) | (dy >= 0 ? 2 : 0);
        var offCurveBit = onCurve ? 0 : 0x80;
        int flag;

        if (dx == 0 && absY < 1280)
        {
            flag = ((absY & 0xF00) >> 7) | (dy >= 0 ? 1 : 0);
            glyphStream.WriteByte((byte)absY);
        }
        else if (dy == 0 && absX < 1280)
        {
            flag = 10 + ((absX & 0xF00) >> 7) | (dx >= 0 ? 1 : 0);
            glyphStream.WriteByte((byte)absX);
        }
        else if (absX is > 0 and < 65 && absY is > 0 and < 65)
        {
            flag = 20 + ((absX - 1) & 0x30) + (((absY - 1) & 0x30) >> 2) + signBits;
            glyphStream.WriteByte((byte)((((absX - 1) & 0x0F) << 4) | ((absY - 1) & 0x0F)));
        }
        else if (absX is > 0 and < 769 && absY is > 0 and < 769)
        {
            flag = 84 + 12 * (((absX - 1) & 0x300) >> 8) + (((absY - 1) & 0x300) >> 6) + signBits;
            glyphStream.WriteByte((byte)(absX - 1));
            glyphStream.WriteByte((byte)(absY - 1));
        }
        else if (absX < 4096 && absY < 4096)
        {
            flag = 120 + signBits;
            glyphStream.WriteByte((byte)(absX >> 4));
            glyphStream.WriteByte((byte)(((absX & 0x0F) << 4) | (absY >> 8)));
            glyphStream.WriteByte((byte)absY);
        }
        else
        {
            flag = 124 + signBits;
            glyphStream.WriteByte((byte)(absX >> 8));
            glyphStream.WriteByte((byte)absX);
            glyphStream.WriteByte((byte)(absY >> 8));
            glyphStream.WriteByte((byte)absY);
        }

        flags.WriteByte((byte)(offCurveBit | flag));
    }

    private static int[] ReadOffsets(byte[] loca, int glyfLength, ushort glyphCount, short indexFormat)
    {
        var entrySize = indexFormat == 0 ? 2 : 4;
        var expectedLength = checked((glyphCount + 1) * entrySize);
        if (loca.Length != expectedLength)
        {
            throw new InvalidDataException("The TrueType 'loca' length does not match the glyph count.");
        }

        var offsets = new int[glyphCount + 1];
        for (var index = 0; index < offsets.Length; index++)
        {
            var offset = indexFormat == 0
                ? (uint)ReadUInt16(loca, index * 2) * 2
                : ReadUInt32(loca, index * 4);
            if (offset > glyfLength || index > 0 && offset < offsets[index - 1])
            {
                throw new InvalidDataException("The TrueType 'loca' table has invalid glyph offsets.");
            }

            offsets[index] = (int)offset;
        }

        return offsets;
    }

    private static byte[] Required(SfntFont font, string tag, int minLength)
    {
        if (!font.TryGetTable(tag, out var data) || data.Length < minLength)
        {
            throw new InvalidDataException($"The '{tag}' table is missing or truncated.");
        }

        return data.ToArray();
    }

    private static void Ensure(ReadOnlySpan<byte> data, int offset, int length)
    {
        if (offset < 0 || length < 0 || offset > data.Length || length > data.Length - offset)
        {
            throw new InvalidDataException("A TrueType glyph record is truncated.");
        }
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static short ReadInt16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt16BigEndian(data[offset..]);

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    private static void SetBit(Span<byte> bitmap, int index) =>
        bitmap[index >> 3] |= (byte)(0x80 >> (index & 7));

    private static void WriteBounds(
        Stream output,
        (short XMin, short YMin, short XMax, short YMax) bounds)
    {
        WriteInt16(output, bounds.XMin);
        WriteInt16(output, bounds.YMin);
        WriteInt16(output, bounds.XMax);
        WriteInt16(output, bounds.YMax);
    }

    private static void Write255UInt16(Stream output, int value)
    {
        if (value is < 0 or > ushort.MaxValue)
        {
            throw new InvalidDataException("A WOFF2 255UInt16 value is out of range.");
        }

        if (value < 253)
        {
            output.WriteByte((byte)value);
        }
        else if (value < 506)
        {
            output.WriteByte(255);
            output.WriteByte((byte)(value - 253));
        }
        else if (value < 762)
        {
            output.WriteByte(254);
            output.WriteByte((byte)(value - 506));
        }
        else
        {
            output.WriteByte(253);
            WriteUInt16(output, (ushort)value);
        }
    }

    private static void WriteUInt16(Stream output, ushort value)
    {
        Span<byte> data = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(data, value);
        output.Write(data);
    }

    private static void WriteInt16(Stream output, short value)
    {
        Span<byte> data = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(data, value);
        output.Write(data);
    }

    private static void WriteUInt32(Stream output, uint value)
    {
        Span<byte> data = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(data, value);
        output.Write(data);
    }
}
